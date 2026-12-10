namespace SmoothRoute;

// Viewport-only presets: keep the original pad's three-plane enum/cycling unchanged.
public enum ViewportPlane { XY, XZ, YZ, VerticalNE, VerticalSE, SlopeX, SlopeY }
public readonly record struct PlaneFrame(RoutePoint U, RoutePoint V, RoutePoint Normal);

public static class ViewportPlanes
{
    public const double EdgeOnCosine = 0.06;
    public static IReadOnlyList<ViewportPlane> All { get; } = Array.AsReadOnly(Enum.GetValues<ViewportPlane>());
    public static ViewportPlane FromAxis(RoutingPlane plane) => plane switch
    {
        RoutingPlane.XY => ViewportPlane.XY, RoutingPlane.XZ => ViewportPlane.XZ, RoutingPlane.YZ => ViewportPlane.YZ,
        _ => throw new ArgumentException("Unknown routing plane.")
    };
    public static string ShortName(ViewportPlane plane) => plane switch
    {
        ViewportPlane.XY => "XY", ViewportPlane.XZ => "XZ", ViewportPlane.YZ => "YZ",
        ViewportPlane.VerticalNE => "NE–SW 45°", ViewportPlane.VerticalSE => "SE–NW 45°",
        ViewportPlane.SlopeX => "Slope +X", ViewportPlane.SlopeY => "Slope +Y",
        _ => throw new ArgumentException("Unknown viewport plane.")
    };
    public static bool IsEdgeOn(ViewportPlane plane, RoutePoint viewDirection)
    {
        var unit = ViewportGeometry.Unit(viewDirection);
        return Math.Abs(ViewportGeometry.Dot(unit, Frame(plane).Normal)) < EdgeOnCosine;
    }
    // Keeps the current plane whenever it is viewable (e.g. isometric 3D views), and when
    // edge-on (e.g. snapped to a ViewCube face) picks the primary plane most face-on:
    // Top/Bottom (±Z) -> XY, Front/Back (±Y) -> XZ, Right/Left (±X) -> YZ.
    public static ViewportPlane BestFacingPlane(RoutePoint viewDirection, ViewportPlane current = ViewportPlane.XY)
    {
        var unit = ViewportGeometry.Unit(viewDirection);
        if (Math.Abs(ViewportGeometry.Dot(unit, Frame(current).Normal)) >= EdgeOnCosine)
            return current;
        var best = ViewportPlane.XY;
        var bestScore = -1.0;
        foreach (var candidate in new[] { ViewportPlane.XY, ViewportPlane.XZ, ViewportPlane.YZ })
        {
            var score = Math.Abs(ViewportGeometry.Dot(unit, Frame(candidate).Normal));
            if (score > bestScore + 1e-9)
            {
                bestScore = score;
                best = candidate;
            }
        }
        return best;
    }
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
    // ViewCube face names, for the session message shown when the plane switches itself.
    // Slides a point along the plane normal until it lies on the plane through `anchor`, keeping
    // its in-plane coordinates. Used when the working plane changes so the drawn leg stays put
    // on screen and the draft keeps its footprint.
    public static RoutePoint ProjectOnto(RoutePoint point, RoutePoint anchor, ViewportPlane plane)
    {
        var normal = Frame(plane).Normal;
        var offset = ViewportGeometry.Dot(ViewportGeometry.Subtract(point, anchor), normal);
        return ViewportGeometry.Subtract(point, ViewportGeometry.Scale(normal, offset));
    }

    public static string FacingName(RoutePoint viewDirection)
    {
        var unit = ViewportGeometry.Unit(viewDirection);
        var (axis, sign) = (Math.Abs(unit.X), 0);
        if (Math.Abs(unit.Y) > axis) { axis = Math.Abs(unit.Y); sign = 1; }
        if (Math.Abs(unit.Z) > axis) { axis = Math.Abs(unit.Z); sign = 2; }
        return sign switch
        {
            0 => unit.X >= 0 ? "Right" : "Left",
            1 => unit.Y >= 0 ? "Back" : "Front",
            _ => unit.Z >= 0 ? "Top" : "Bottom"
        };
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
