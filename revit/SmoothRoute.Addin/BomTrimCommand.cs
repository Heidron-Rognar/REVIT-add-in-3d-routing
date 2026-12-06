using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class BomTrimCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        const string title = "SmoothRoute — Split With Gap (1 mm, keep both)";
        var applied = false;
        try
        {
            var application = commandData.Application;
            var ui = application.ActiveUIDocument;
            if (ui is null || ui.Document.IsFamilyDocument || ui.Document.IsReadOnly || ui.Document.IsModifiable)
            { TaskDialog.Show(title, "Open an editable project COPY and finish any active edit first."); return Result.Cancelled; }
            if (ViewportRouteSession.Current is not null || LabelSelectionSession.Current is not null)
            { TaskDialog.Show(title, "Finish or cancel the current routing/label selection before splitting with a gap. Nothing has been changed."); return Result.Cancelled; }
            if (ui.ActiveView is not ViewSection view || view.IsTemplate ||
                view.ViewType is not (ViewType.Section or ViewType.Elevation) || Math.Abs(view.ViewDirection.Z) > 1e-6 ||
                Math.Abs(view.RightDirection.Z) > 1e-6)
            { TaskDialog.Show(title, "Open a straight vertical elevation or section view first (not a 3D/perspective, plan, detail or tilted section). Draw a finite horizontal line across visible straight pipes, ducts and conduits. Only crossings inside its span are cut."); return Result.Cancelled; }
            var document = ui.Document;
            BomCutStroke stroke;
            // Native snaps choose the start. The live finite red stroke supplies
            // the second click; restore the temporary work plane before cutting.
            using (var input = new TransactionGroup(document, "SmoothRoute — temporary cutting work plane"))
            {
                if (input.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start temporary cut input.");
                try
                {
                    using (var setup = new Transaction(document, "Temporary cut work plane"))
                    {
                        if (setup.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not prepare cut input.");
                        var failures = BomTrimFailures.Configure(setup);
                        view.SketchPlane = SketchPlane.Create(document, Plane.CreateByNormalAndOrigin(view.ViewDirection, view.Origin));
                        failures.Commit(setup);
                    }
                    const ObjectSnapTypes snaps = ObjectSnapTypes.Endpoints | ObjectSnapTypes.Midpoints | ObjectSnapTypes.Intersections | ObjectSnapTypes.Nearest | ObjectSnapTypes.Points;
                    var first = ui.Selection.PickPoint(snaps, "Split with gap: pick the START of the cutting line (native snaps). Second click CUTS visible crossing straights. Use a project copy. Esc cancels.");
                    if (ui.ActiveView.Id != view.Id) throw new InvalidOperationException("The active view changed during the elevation pick. Restart the command.");
                    var uiView = ui.GetOpenUIViews().FirstOrDefault(v => v.ViewId == view.Id)
                        ?? throw new InvalidOperationException("The elevation/section viewport is no longer open.");
                    var rectangle = uiView.GetWindowRectangle(); var corners = uiView.GetZoomCorners();
                    var bounds = new ScreenBounds(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
                    var right = view.RightDirection; var up = view.UpDirection;
                    var u0 = Math.Min(corners[0].DotProduct(right), corners[1].DotProduct(right));
                    var u1 = Math.Max(corners[0].DotProduct(right), corners[1].DotProduct(right));
                    var v0 = Math.Min(corners[0].DotProduct(up), corners[1].DotProduct(up));
                    var v1 = Math.Max(corners[0].DotProduct(up), corners[1].DotProduct(up));
                    if (bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top || u1 <= u0 || v1 <= v0)
                        throw new InvalidOperationException("The view cannot be projected. Restore the elevation window and try again.");
                    // A snapped 3D edge can be at another depth. Project only XY
                    // onto the view plane, preserving its exact chosen Z.
                    var normal = view.ViewDirection;
                    var horizontalNormal = new XYZ(normal.X, normal.Y, 0);
                    var depth = (first - view.Origin).DotProduct(normal) / horizontalNormal.DotProduct(normal);
                    first = new XYZ(first.X - horizontalNormal.X * depth, first.Y - horizontalNormal.Y * depth, first.Z);
                    var horizontalRight = new XYZ(normal.Y, -normal.X, 0).Normalize();
                    if (horizontalRight.DotProduct(right) < 0) horizontalRight = -horizontalRight;
                    var startScreen = new ScreenPosition(bounds.Left + (first.DotProduct(right) - u0) / (u1 - u0) * (bounds.Right - bounds.Left),
                        bounds.Bottom - (first.DotProduct(up) - v0) / (v1 - v0) * (bounds.Bottom - bounds.Top));
                    if (!bounds.Contains(startScreen)) throw new InvalidOperationException("The chosen elevation is outside the viewport. Zoom/pan to it and restart.");
                    var lineInput = new BomTrimLineWindow(bounds, startScreen, (u1 - u0) / (bounds.Right - bounds.Left),
                        document.Application.ShortCurveTolerance, "First-point elevation locked (native snaps enabled)");
                    _ = new WindowInteropHelper(lineInput) { Owner = application.MainWindowHandle };
                    if (lineInput.ShowDialog() != true) return Result.Cancelled;
                    var endpoint = BomTrimLineSpan.Endpoint(new(first.X * 304.8, first.Y * 304.8, first.Z * 304.8),
                        new(horizontalRight.X, horizontalRight.Y, 0), lineInput.SignedWidth * 304.8);
                    var second = new XYZ(endpoint.X / 304.8, endpoint.Y / 304.8, first.Z);
                    stroke = new(first.Z, first.DotProduct(right), second.DotProduct(right));
                    stroke.Validate();
                }
                finally
                {
                    if (input.GetStatus() == TransactionStatus.Started && input.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Could not restore the original work plane/preview. No split was applied.");
                }
            }
            if (!document.IsValidObject || application.ActiveUIDocument is not { } active || !active.Document.Equals(document) || active.ActiveView.Id != view.Id)
                throw new InvalidOperationException("Active project/view changed. Run the tool again; no split was applied.");
            var scope = new BomCutViewScope(view, stroke);
            var plan = BomTrimReader.Read(document, scope);
            if (plan.Items.Count == 0)
            {
                TaskDialog.Show(title, "No visible straight pipe, duct or conduit centerlines cross this line segment. Nothing changed.");
                return Result.Cancelled;
            }
            var results = BomTrimOperation.Apply(document, scope, plan);
            applied = true;
            RouteAnnotationDisplay.Invalidate();
            var successful = results.Where(r => r.SecondId.HasValue).ToArray();
            if (successful.Length > 0)
                ui.Selection.SetElementIds(successful.SelectMany(r => new[] { new ElementId(r.Id), new ElementId(r.SecondId!.Value) }).ToArray());
            ui.RefreshActiveView();
            var skipped = results.Count - successful.Length;
            // Successful two-click cuts return directly to the model. Only a
            // skipped/failed run needs a report; never silently claim success.
            if (skipped > 0)
            {
                var resultWindow = new BomTrimWindow($"{successful.Length:N0} straights split with a 1 mm gap; both pieces kept. {skipped:N0} skipped unchanged. Only this visible line segment was targeted.", results);
                _ = new WindowInteropHelper(resultWindow) { Owner = application.MainWindowHandle };
                resultWindow.ShowDialog();
            }
            return Result.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return applied ? Result.Succeeded : Result.Cancelled; }
        catch (Exception ex)
        {
            if (applied)
            {
                TaskDialog.Show(title, "The cutting operation finished, but displaying its results failed. If any splits succeeded, use one Undo if needed. " + ex.Message);
                return Result.Succeeded;
            }
            message = "Split With Gap did not complete: " + ex.Message; return Result.Failed;
        }
    }
}
