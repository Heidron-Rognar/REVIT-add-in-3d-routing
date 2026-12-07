namespace SmoothRoute;

// One existing run to stay away from: a centreline segment plus the radius of the space it
// occupies (half the pipe diameter — or half the diagonal of a rectangular duct — plus any
// insulation wrapped around it).
public readonly record struct RouteObstacle(RoutePoint Start, RoutePoint End, double RadiusMm);

// A solid body to stay out of, as an axis-aligned box in model millimetres: a fitting's or a
// piece of mechanical equipment's bounding box. Inflated by the route radius plus clearance
// before it is tested, which is slightly conservative at the corners (a box has square
// corners where the real body has none).
public readonly record struct RouteObstacleBox(RoutePoint Min, RoutePoint Max)
{
    public bool Contains(RoutePoint point, double toleranceMm) =>
        point.X >= Min.X - toleranceMm && point.X <= Max.X + toleranceMm &&
        point.Y >= Min.Y - toleranceMm && point.Y <= Max.Y + toleranceMm &&
        point.Z >= Min.Z - toleranceMm && point.Z <= Max.Z + toleranceMm;
}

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
        double clearanceMm = DefaultClearanceMm, IReadOnlyList<RouteObstacleBox>? boxes = null)
    {
        if (!double.IsFinite(routeRadiusMm) || routeRadiusMm < 0)
            throw new ArgumentException("The route radius must be zero or positive.");
        if (!double.IsFinite(clearanceMm) || clearanceMm < 0)
            throw new ArgumentException("The clearance must be zero or positive.");
        RouteRadiusMm = routeRadiusMm;
        ClearanceMm = clearanceMm;
        Obstacles = obstacles ?? Array.Empty<RouteObstacle>();
        Boxes = boxes ?? Array.Empty<RouteObstacleBox>();
    }

    public double RouteRadiusMm { get; }
    public double ClearanceMm { get; }
    public IReadOnlyList<RouteObstacle> Obstacles { get; }
    public IReadOnlyList<RouteObstacleBox> Boxes { get; }

    // Runs plus bodies: what the "every candidate hits N nearby runs" message counts.
    public int Count => Obstacles.Count + Boxes.Count;

    public bool IsClear(IReadOnlyList<RoutePoint> points)
    {
        var inflate = RouteRadiusMm + ClearanceMm;
        for (var i = 1; i < points.Count; i++)
        {
            var from = points[i - 1];
            var to = points[i];
            foreach (var obstacle in Obstacles)
                if (SegmentDistance(from, to, obstacle.Start, obstacle.End) <
                    RouteRadiusMm + obstacle.RadiusMm + ClearanceMm)
                    return false;
            foreach (var box in Boxes)
                if (SegmentHitsBox(from, to,
                    new RoutePoint(box.Min.X - inflate, box.Min.Y - inflate, box.Min.Z - inflate),
                    new RoutePoint(box.Max.X + inflate, box.Max.Y + inflate, box.Max.Z + inflate)))
                    return false;
        }
        return true;
    }

    // Drops the bodies that already sit on a connection point: the union/elbow/equipment the
    // route is joining must not count as an obstacle to itself.
    public static IReadOnlyList<RouteObstacleBox> ExcludingBoxesAt(IReadOnlyList<RouteObstacleBox> boxes,
        IReadOnlyList<RoutePoint> points, double toleranceMm = 25) =>
        boxes.Where(box => !points.Any(point => box.Contains(point, toleranceMm))).ToList();

    // Slab test: does the segment a→b pass through the box? Exact for boxes, which is why the
    // box is inflated by the route radius + clearance before this is called.
    public static bool SegmentHitsBox(RoutePoint a, RoutePoint b, RoutePoint min, RoutePoint max)
    {
        var t0 = 0d;
        var t1 = 1d;
        if (!Slab(a.X, b.X, min.X, max.X, ref t0, ref t1)) return false;
        if (!Slab(a.Y, b.Y, min.Y, max.Y, ref t0, ref t1)) return false;
        if (!Slab(a.Z, b.Z, min.Z, max.Z, ref t0, ref t1)) return false;
        return t0 <= t1;
    }

    private static bool Slab(double a, double b, double min, double max, ref double t0, ref double t1)
    {
        var direction = b - a;
        if (Math.Abs(direction) < 1e-12) return a >= min && a <= max;
        var enter = (min - a) / direction;
        var exit = (max - a) / direction;
        if (enter > exit) (enter, exit) = (exit, enter);
        t0 = Math.Max(t0, enter);
        t1 = Math.Min(t1, exit);
        return t0 <= t1;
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
