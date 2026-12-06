namespace SmoothRoute;

public readonly record struct ConduitSplitPlan(RoutePoint OuterStart, RoutePoint Junction, RoutePoint OuterEnd);

// Plan only: conduit splitting uses a copied curve plus two trims, not pipe/duct BreakCurve.
public static class ConduitGeometry
{
    public static ConduitSplitPlan PlanSplit(RoutePoint start, RoutePoint end, RoutePoint junction, double clearanceMm)
    {
        static bool Finite(RoutePoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
        if (!Finite(start) || !Finite(end) || !Finite(junction) || !double.IsFinite(clearanceMm) || clearanceMm <= 0)
            throw new ArgumentException("Conduit split points must be finite and clearance must be positive.");
        var length = RouteGeometry.Distance(start, end);
        if (!double.IsFinite(length) || length <= 2 * clearanceMm)
            throw new ArgumentException("This conduit is too short for a safe interior tee attempt.");
        var axis = ViewportGeometry.Scale(ViewportGeometry.Subtract(end, start), 1 / length);
        var along = ViewportGeometry.Dot(ViewportGeometry.Subtract(junction, start), axis);
        var projected = ViewportGeometry.Add(start, ViewportGeometry.Scale(axis, along));
        if (RouteGeometry.Distance(projected, junction) > 0.0001 || along < clearanceMm || length - along < clearanceMm)
            throw new ArgumentException("The conduit tee must be on the centreline and away from both original outer endpoints.");
        return new(start, junction, end);
    }
}
