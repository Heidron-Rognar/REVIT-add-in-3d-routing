using Autodesk.Revit.DB;

namespace SmoothRoute;

// Captured after the temporary work-plane transaction has been rolled back.
// View collector supplies phase/filter/temporary-visibility candidates; exact
// centerline-hit checks below stop a partially cropped run being cut off-crop.
internal sealed class BomCutViewScope
{
    public ViewSection View { get; }
    public BomCutStroke Stroke { get; }
    private readonly XYZ _right, _up;
    private readonly BoundingBoxXYZ _crop;
    private readonly bool _farClip;
    private readonly RoutePoint[][] _regions;
    public BomCutViewScope(ViewSection view, BomCutStroke stroke)
    {
        stroke.Validate(); View = view; Stroke = stroke;
        _right = view.RightDirection; _up = view.UpDirection;
        _crop = view.CropBox ?? throw new InvalidOperationException("Cannot resolve the elevation/section depth.");
        var far = view.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING);
        if (far is null) throw new InvalidOperationException("Cannot resolve the elevation/section far-clip mode.");
        _farClip = far.AsInteger() != 0;
        if (view.CropBoxActive)
        {
            using var manager = view.GetCropRegionShapeManager();
            if (manager.NumberOfSplitRegions > 1)
                throw new InvalidOperationException("Use an unsplit elevation/section for line cutting; moved split-crop regions are not supported.");
            _regions = manager.GetCropShape().Select(loop => loop.SelectMany(c => c.Tessellate())
                .Select(p => new RoutePoint(p.DotProduct(_right), p.DotProduct(_up), 0)).ToArray()).ToArray();
            if (_regions.Length == 0) throw new InvalidOperationException("The active crop shape could not be read; no runs were cut.");
        }
        else _regions = Array.Empty<RoutePoint[]>();
    }
    public bool Crosses(Element element, Line line, out double fraction)
    {
        fraction = 0;
        if (element.IsHidden(View) || View.GetCategoryHidden(element.Category!.Id)) return false;
        if (View.IsInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate) &&
            !View.IsElementVisibleInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate, element.Id)) return false;
        foreach (var filterId in View.GetFilters())
        {
            if (View.GetFilterVisibility(filterId)) continue;
            var filter = element.Document.GetElement(filterId);
            if (filter is ParameterFilterElement parameterFilter && parameterFilter.GetElementFilter().PassesFilter(element)) return false;
            if (filter is SelectionFilterElement selectionFilter && selectionFilter.GetElementIds().Contains(element.Id)) return false;
        }
        var a = line.GetEndPoint(0); var b = line.GetEndPoint(1);
        if (!Stroke.Crosses(a.DotProduct(_right), a.DotProduct(_up), b.DotProduct(_right), b.DotProduct(_up), out fraction)) return false;
        var hit = line.Evaluate(fraction, true);
        var local = _crop.Transform.Inverse.OfPoint(hit);
        if (!BomCutCrop.InDepth(local.Z, _crop.Min.Z, _crop.Max.Z, _farClip)) return false;
        return _regions.Length == 0 || _regions.Any(polygon => BomCutCrop.Contains(polygon, new(hit.DotProduct(_right), hit.DotProduct(_up), 0)));
    }
}
