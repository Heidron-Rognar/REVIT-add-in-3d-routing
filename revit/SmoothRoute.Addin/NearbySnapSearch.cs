using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace SmoothRoute;

internal sealed record NearbySnapChoice(string Key, ElementId TargetId, XYZ Point, bool Endpoint, bool Takeoff,
    XYZ MainStart, XYZ MainEnd, double Pixels, double GapMm, string Name, RouteDestination? Destination, string Error)
{
    public bool CanUse => Destination is not null && string.IsNullOrEmpty(Error);
}
internal sealed record NearbySnapResults(IReadOnlyList<NearbySnapChoice> Choices, bool Limited);

// Called only in ExternalEvent API context; read-only, bounded neighborhood searches.
// View collectors respect view visibility, not occlusion. Confirmation is always explicit.
internal static class NearbySnapSearch
{
    private sealed record Raw(MEPCurve Main, XYZ Point, int Port, double Pixels, double GapMm, XYZ Start, XYZ End);
    public static NearbySnapResults Find(UIDocument uiDocument, RouteOptions options, XYZ anchor, RoutePoint cursor,
        ScreenPosition pointer, ScreenBounds bounds, XYZ lowerLeft, XYZ upperRight, double reachMm,
        bool ductTakeoff, ElementId? sourceId, Action<RoutePoint, RouteDestination?> validateCandidate)
    {
        var document = uiDocument.Document; var view = uiDocument.ActiveView;
        var c = Feet(cursor); var reach = reachMm / 304.8;
        var extent = new XYZ(reach, reach, reach);
        using var outline = new Outline(c - extent, c + extent);
        using var filter = new BoundingBoxIntersectsFilter(outline);
        var type = options.IsConduit ? typeof(Conduit) : options.IsPipe ? typeof(Pipe) : typeof(Duct);
        using var collector = new FilteredElementCollector(document, view.Id);
        var elements = collector.OfClass(type).WherePasses(filter)
            .WhereElementIsNotElementType().Cast<MEPCurve>().Where(e => sourceId is null || e.Id != sourceId).Take(257).ToList();
        var limited = elements.Count > 256;
        var raw = new List<Raw>();
        var span = upperRight - lowerLeft;
        var pixelsPerFoot = Math.Max((bounds.Right - bounds.Left) / Math.Max(1e-8, Math.Abs(span.DotProduct(view.RightDirection))),
            (bounds.Bottom - bounds.Top) / Math.Max(1e-8, Math.Abs(span.DotProduct(view.UpDirection))));
        bool Screen(XYZ point, out ScreenPosition screen) => NearbySnapGeometry.TryToScreen(Mm(point), bounds,
            Mm(lowerLeft), Mm(upperRight), V(view.RightDirection), V(view.UpDirection), out screen);
        foreach (var main in elements.Take(256))
        {
            try
            {
                if (main.Location is not LocationCurve { Curve: Line line }) continue;
                var start = line.GetEndPoint(0); var end = line.GetEndPoint(1);
                var diameter = main is Pipe pipe ? pipe.Diameter : main is Conduit
                    ? main.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.AsDouble() ?? 0
                    : Math.Max(main.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM)?.AsDouble() ?? 0,
                        Math.Max(main.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() ?? 0,
                            main.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() ?? 0));
                var pixelRadius = 32 + Math.Clamp(diameter / 2 * pixelsPerFoot, 0, 48);
                void Candidate(XYZ point, int port)
                {
                    if (!NearbySnapGeometry.WithinReach(cursor, Mm(point), reachMm) || !Screen(point, out var screen) || !bounds.Contains(screen)) return;
                    var distance = NearbySnapGeometry.PixelDistance(screen, pointer);
                    if (distance <= pixelRadius) raw.Add(new(main, point, port, distance, c.DistanceTo(point) * 304.8, start, end));
                }
                var before = raw.Count;
                if (!ductTakeoff) { Candidate(start, 0); Candidate(end, 1); }
                var along = (anchor - start).DotProduct(line.Direction);
                if (along > 0 && along < start.DistanceTo(end)) Candidate(start + line.Direction * along, 2);
                // The body can be genuinely close even when its connectable 90° foot is
                // elsewhere. Show an amber alignment hint instead of silently showing nothing.
                if (raw.Count == before)
                {
                    var body = Math.Clamp((c - start).DotProduct(line.Direction), 0, start.DistanceTo(end));
                    Candidate(start + line.Direction * body, 3);
                }
            }
            catch (Exception) { /* A stale/unsupported element must not terminate a valid route draft. */ }
        }
        var choices = new List<NearbySnapChoice>();
        var ranked = raw.OrderBy(r => r.Pixels).ThenBy(r => r.GapMm).ThenBy(r => r.Main.Id.ToString()).ThenBy(r => r.Port).ToList();
        limited |= ranked.Count > 12;
        foreach (var item in ranked.Take(12))
        {
            RouteDestination? destination = null; var error = "";
            try
            {
                if (item.Port == 3) throw new ArgumentException("This main is near, but no endpoint/perpendicular finish is within the guide reach here. Move/undo your last route point or hover nearer its 90° projection onto the main.");
                destination = RouteDestination.Capture(uiDocument, options, anchor, item.Main.Id, item.Point,
                    ductTakeoff, sourceId, endpoint: item.Port is 0 or 1);
                validateCandidate(Mm(destination.Point), destination);
            }
            catch (Exception ex) { destination = null; error = ex.Message; }
            var category = options.IsConduit ? "CONDUIT" : options.IsPipe ? "PIPE" : "DUCT";
            choices.Add(new($"{item.Main.Id}:{item.Port}", item.Main.Id, item.Point, item.Port is 0 or 1, ductTakeoff,
                item.Start, item.End, item.Pixels, item.GapMm, $"{category} {item.Main.Id} · {(item.Port == 3 ? "near main · alignment needed" : item.Port == 2 ? "interior branch" : "endpoint")}", destination, error));
        }
        return new(choices, limited);
    }
    private static XYZ Feet(RoutePoint p) => new(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint V(XYZ p) => new(p.X, p.Y, p.Z);
}
