namespace SmoothRoute;

// One existing run to stay away from: a centreline segment plus the radius of the space it
// occupies (half the pipe diameter, or half the diagonal of a rectangular duct).
public readonly record struct RouteObstacle(RoutePoint Start, RoutePoint End, double RadiusMm);

// Everything a candidate route must clear. Revit-free on purpose: the Revit side only reads
// element centrelines into this list, so the rejection rule itself is covered by the core
// checks instead of needing a model.
//
// Two centre-lines closer than (this route's radius + the obstacle's radius + clearance) are
// a clash. That is a cylinder-versus-cylinder test, not a solid Booleans: insulation, fittings
// and equipment bodies are not in here yet.
public sealed class RouteClearanceField
{
    public const double DefaultClearanceMm = 50;

    public RouteClearanceField(double routeRadiusMm, IReadOnlyList<RouteObstacle>? obstacles,
        double clearanceMm = DefaultClearanceMm)
    {
        if (!double.IsFinite(routeRadiusMm) || routeRadiusMm < 0)
            throw new ArgumentException("The route radius must be zero or positive.");
        if (!double.IsFinite(clearanceMm) || clearanceMm < 0)
            throw new ArgumentException("The clearance must be zero or positive.");
        RouteRadiusMm = routeRadiusMm;
        ClearanceMm = clearanceMm;
        Obstacles = obstacles ?? Array.Empty<RouteObstacle>();
    }

    public double RouteRadiusMm { get; }
    public double ClearanceMm { get; }
    public IReadOnlyList<RouteObstacle> Obstacles { get; }

    public bool IsClear(IReadOnlyList<RoutePoint> points)
    {
        for (var i = 1; i < points.Count; i++)
            foreach (var obstacle in Obstacles)
                if (SegmentDistance(points[i - 1], points[i], obstacle.Start, obstacle.End) <
                    RouteRadiusMm + obstacle.RadiusMm + ClearanceMm)
                    return false;
        return true;
    }

    // Shortest distance between two 3D segments, clamped at both ends.
    public static double SegmentDistance(RoutePoint a0, RoutePoint a1, RoutePoint b0, RoutePoint b1)
    {
        var d1 = ViewportGeometry.Subtract(a1, a0);
        var d2 = ViewportGeometry.Subtract(b1, b0);
        var r = ViewportGeometry.Subtract(a0, b0);
        var a = ViewportGeometry.Dot(d1, d1);
        var e = ViewportGeometry.Dot(d2, d2);
        var f = ViewportGeometry.Dot(d2, r);
        const double eps = 1e-12;
        double s, t;
        if (a <= eps && e <= eps) return RouteGeometry.Distance(a0, b0);
        if (a <= eps) { s = 0; t = Clamp01(f / e); }
        else
        {
            var c = ViewportGeometry.Dot(d1, r);
            if (e <= eps) { t = 0; s = Clamp01(-c / a); }
            else
            {
                var b = ViewportGeometry.Dot(d1, d2);
                var denominator = a * e - b * b;
                s = denominator > eps ? Clamp01((b * f - c * e) / denominator) : 0;
                t = (b * s + f) / e;
                if (t < 0) { t = 0; s = Clamp01(-c / a); }
                else if (t > 1) { t = 1; s = Clamp01((b - c) / a); }
            }
        }
        var closest1 = ViewportGeometry.Add(a0, ViewportGeometry.Scale(d1, s));
        var closest2 = ViewportGeometry.Add(b0, ViewportGeometry.Scale(d2, t));
        return RouteGeometry.Distance(closest1, closest2);
    }

    private static double Clamp01(double value) => value < 0 ? 0 : value > 1 ? 1 : value;
}
