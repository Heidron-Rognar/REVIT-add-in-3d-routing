namespace SmoothRoute;

public enum RoutingPlane { XY, XZ, YZ }

// Millimetre plane-local input, shared by the native routing pad and core tests.
public static class PlaneRouting
{
    public static RoutingPlane Cycle(RoutingPlane plane, bool reverse = false) =>
        (RoutingPlane)(((int)plane + (reverse ? 2 : 1)) % 3);

    public static (int U, int V) Axes(RoutingPlane plane) => plane switch
    {
        RoutingPlane.XY => (0, 1), RoutingPlane.XZ => (0, 2), RoutingPlane.YZ => (1, 2),
        _ => throw new ArgumentException("Unknown routing plane.")
    };

    public static double Component(RoutePoint p, int axis) => axis switch
    {
        0 => p.X, 1 => p.Y, 2 => p.Z, _ => throw new ArgumentException("Unknown axis.")
    };

    private static RoutePoint Set(RoutePoint p, int axis, double value) => axis switch
    {
        0 => p with { X = value }, 1 => p with { Y = value }, 2 => p with { Z = value },
        _ => throw new ArgumentException("Unknown axis.")
    };

    public static RoutePoint Constrain(RoutePoint candidate, RoutePoint anchor, RoutingPlane plane, double snap, bool ortho)
    {
        if (!double.IsFinite(snap) || snap <= 0 ||
            new[] { candidate.X, candidate.Y, candidate.Z, anchor.X, anchor.Y, anchor.Z }.Any(n => !double.IsFinite(n)))
            throw new ArgumentException("Plane picking requires finite coordinates and a positive snap interval.");
        var (u, v) = Axes(plane);
        var du = Math.Round((Component(candidate, u) - Component(anchor, u)) / snap, MidpointRounding.AwayFromZero) * snap;
        var dv = Math.Round((Component(candidate, v) - Component(anchor, v)) / snap, MidpointRounding.AwayFromZero) * snap;
        if (ortho)
        {
            if (Math.Abs(du) >= Math.Abs(dv)) dv = 0;
            else du = 0;
        }
        return Set(Set(anchor, u, Component(anchor, u) + du), v, Component(anchor, v) + dv);
    }
}
