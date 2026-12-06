namespace SmoothRoute;

// Revit-independent mm geometry for an interior tee anchor. Click projection is in the view
// plane: GlobalPoint.Z on a pipe's surface/plan view is not a reliable centreline elevation.
public static class BranchGeometry
{
    public static RoutePoint ProjectPick(RoutePoint start, RoutePoint end, RoutePoint click,
        RoutePoint viewRight, RoutePoint viewUp, double clearanceMm)
    {
        static bool Finite(RoutePoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
        if (!Finite(start) || !Finite(end) || !Finite(click) || !Finite(viewRight) || !Finite(viewUp) ||
            !double.IsFinite(clearanceMm) || clearanceMm <= 0)
            throw new ArgumentException("Tee picking requires finite points and positive end clearance.");
        var axis = ViewportGeometry.Subtract(end, start);
        var length = RouteGeometry.Distance(start, end);
        if (length <= 2 * clearanceMm) throw new ArgumentException("This pipe is too short for an interior branch. Choose a longer pipe or use an open-end extension.");
        var x = ViewportGeometry.Dot(axis, viewRight); var y = ViewportGeometry.Dot(axis, viewUp);
        var denominator = x * x + y * y;
        if (denominator < 1 || Math.Sqrt(denominator) / length < 0.05)
            throw new ArgumentException("The pipe is nearly end-on in this view. Orbit to see its length before picking a tee position.");
        var delta = ViewportGeometry.Subtract(click, start);
        var t = (ViewportGeometry.Dot(delta, viewRight) * x + ViewportGeometry.Dot(delta, viewUp) * y) / denominator;
        if (t <= 0 || t >= 1 || t * length < clearanceMm || (1 - t) * length < clearanceMm)
            throw new ArgumentException($"Pick an interior point at least {clearanceMm:0.##} mm from either end. This guard is not a fitting-clearance guarantee.");
        return ViewportGeometry.Add(start, ViewportGeometry.Scale(axis, t));
    }

    public static void ValidatePerpendicular(RoutePoint runAxis, RoutePoint branchDirection)
    {
        var a = RouteGeometry.Distance(new RoutePoint(0, 0, 0), runAxis);
        var b = RouteGeometry.Distance(new RoutePoint(0, 0, 0), branchDirection);
        if (!double.IsFinite(a) || !double.IsFinite(b) || a <= 1e-12 || b <= 1e-12)
            throw new ArgumentException("Tee directions must be finite and nonzero.");
        if (Math.Abs(ViewportGeometry.Dot(ViewportGeometry.Scale(runAxis, 1 / a), ViewportGeometry.Scale(branchDirection, 1 / b))) > 1e-6)
            throw new ArgumentException("Mid-pipe tees currently require a 90° first branch segment, perpendicular to the selected pipe. Change the plane/direction; no inline or angled wye branch is supported.");
    }
}
