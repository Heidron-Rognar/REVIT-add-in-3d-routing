namespace SmoothRoute;

// Viewport-only presets: keep the original pad's three-plane enum/cycling unchanged.
public enum ViewportPlane { XY, XZ, YZ, VerticalNE, VerticalSE, SlopeX, SlopeY }
public readonly record struct PlaneFrame(RoutePoint U, RoutePoint V, RoutePoint Normal);

public static class ViewportPlanes
{
    public static IReadOnlyList<ViewportPlane> All { get; } = Array.AsReadOnly(Enum.GetValues<ViewportPlane>());
    public static ViewportPlane FromAxis(RoutingPlane plane) => plane switch
    {
        RoutingPlane.XY => ViewportPlane.XY, RoutingPlane.XZ => ViewportPlane.XZ, RoutingPlane.YZ => ViewportPlane.YZ,
        _ => throw new ArgumentException("Unknown routing plane.")
    };
    public static ViewportPlane Cycle(ViewportPlane plane, bool reverse = false)
    {
        _ = Frame(plane);
        if (IsDiagonal(plane)) return reverse ? ViewportPlane.YZ : ViewportPlane.XY;
        return (ViewportPlane)(((int)plane + (reverse ? 2 : 1)) % 3);
    }
    public static bool IsDiagonal(ViewportPlane plane)
    {
        _ = Frame(plane);
        return (int)plane >= (int)ViewportPlane.VerticalNE;
    }
    public static ViewportPlane CycleDiagonal(ViewportPlane plane, bool reverse = false)
    {
        if (!IsDiagonal(plane)) return reverse ? ViewportPlane.SlopeY : ViewportPlane.VerticalNE;
        return (ViewportPlane)(3 + ((int)plane - 3 + (reverse ? 3 : 1)) % 4);
    }
    public static string Label(ViewportPlane plane) => plane switch
    {
        ViewportPlane.XY => "XY · horizontal", ViewportPlane.XZ => "XZ · vertical", ViewportPlane.YZ => "YZ · vertical",
        ViewportPlane.VerticalNE => "Diagonal vertical · NE–SW 45°",
        ViewportPlane.VerticalSE => "Diagonal vertical · SE–NW 45°",
        ViewportPlane.SlopeX => "Sloped · +X rise 45°", ViewportPlane.SlopeY => "Sloped · +Y rise 45°",
        _ => throw new ArgumentException("Unknown viewport plane.")
    };
    public static PlaneFrame Frame(ViewportPlane plane)
    {
        var s = Math.Sqrt(0.5);
        var (u, v) = plane switch
        {
            ViewportPlane.XY => (new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0)),
            ViewportPlane.XZ => (new RoutePoint(1, 0, 0), new RoutePoint(0, 0, 1)),
            ViewportPlane.YZ => (new RoutePoint(0, 1, 0), new RoutePoint(0, 0, 1)),
            ViewportPlane.VerticalNE => (new RoutePoint(s, s, 0), new RoutePoint(0, 0, 1)),
            ViewportPlane.VerticalSE => (new RoutePoint(s, -s, 0), new RoutePoint(0, 0, 1)),
            ViewportPlane.SlopeX => (new RoutePoint(s, 0, s), new RoutePoint(0, 1, 0)),
            ViewportPlane.SlopeY => (new RoutePoint(1, 0, 0), new RoutePoint(0, s, s)),
            _ => throw new ArgumentException("Unknown viewport plane.")
        };
        return new(u, v, new RoutePoint(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X));
    }
    public static RoutePoint Constrain(RoutePoint candidate, RoutePoint anchor, ViewportPlane plane, double snap, bool ortho, bool diagonal45 = false)
    {
        if (!double.IsFinite(snap) || snap <= 0 ||
            new[] { candidate.X, candidate.Y, candidate.Z, anchor.X, anchor.Y, anchor.Z }.Any(n => !double.IsFinite(n)))
            throw new ArgumentException("Plane picking requires finite coordinates and a positive snap interval.");
        var frame = Frame(plane);
        var delta = ViewportGeometry.Subtract(candidate, anchor);
        var u = Math.Round(ViewportGeometry.Dot(delta, frame.U) / snap, MidpointRounding.AwayFromZero) * snap;
        var v = Math.Round(ViewportGeometry.Dot(delta, frame.V) / snap, MidpointRounding.AwayFromZero) * snap;
        if (diagonal45)
        {
            var distance = Math.Round((Math.Abs(u) + Math.Abs(v)) / (2 * snap), MidpointRounding.AwayFromZero) * snap;
            u = Math.CopySign(distance, u); v = Math.CopySign(distance, v);
        }
        else if (ortho) { if (Math.Abs(u) >= Math.Abs(v)) v = 0; else u = 0; }
        return ViewportGeometry.Add(anchor, ViewportGeometry.Add(ViewportGeometry.Scale(frame.U, u), ViewportGeometry.Scale(frame.V, v)));
    }
}

// Resolved in the UI before releasing the overlay: Tab+Space takes priority over hold-Space
// navigation even when Revit's ExternalEvent is delayed. Any next action consumes the prefix.
public sealed class PlaneShortcutPrefix
{
    private long? _tabAt;
    private bool _reverse;
    public void Arm(long nowMs, bool reverse) { _tabAt = nowMs; _reverse = reverse; }
    public void Cancel() => _tabAt = null;
    public bool TrySpace(long nowMs, out bool reverse, bool tabHeld = false, bool shiftDown = false)
    {
        reverse = _reverse;
        var armed = _tabAt; Cancel();
        if (tabHeld) { reverse = shiftDown; return true; }
        return armed is { } at && nowMs >= at && nowMs - at <= CompassShortcuts.PrefixTimeoutMs;
    }
}
