namespace SmoothRoute;

// A finite 2D stroke in elevation/section view coordinates. U follows view-right;
// V follows view-up. Intersections are tested in projection, so horizontal,
// vertical, diagonal and sloped visible run centerlines all behave like the drawn cut.
public readonly record struct BomCutStroke(double StartU, double StartV, double EndU, double EndV)
{
    public double Length => Math.Sqrt((EndU - StartU) * (EndU - StartU) + (EndV - StartV) * (EndV - StartV));
    public void Validate()
    {
        if (!double.IsFinite(StartU) || !double.IsFinite(StartV) || !double.IsFinite(EndU) || !double.IsFinite(EndV) ||
            !double.IsFinite(Length) || Length <= 1e-7)
            throw new ArgumentException("Draw a nonzero finite cutting line.");
    }

    // Returns the fraction along the projected run at the unique finite 2D
    // intersection. Parallel/overlapping projections have no unique cut point.
    public bool Crosses(double runStartU, double runStartV, double runEndU, double runEndV, out double fraction)
    {
        Validate(); fraction = 0;
        if (!double.IsFinite(runStartU) || !double.IsFinite(runStartV) || !double.IsFinite(runEndU) || !double.IsFinite(runEndV))
            throw new ArgumentException("Invalid projected straight-run coordinates.");
        var rx = runEndU - runStartU; var ry = runEndV - runStartV;
        var sx = EndU - StartU; var sy = EndV - StartV;
        var denominator = Cross(rx, ry, sx, sy);
        var scale = Math.Sqrt((rx * rx + ry * ry) * (sx * sx + sy * sy));
        if (!double.IsFinite(denominator) || !double.IsFinite(scale)) throw new ArgumentException("Invalid projected stroke intersection.");
        if (scale <= 1e-14 || Math.Abs(denominator) <= 1e-12 * scale) return false;
        var qx = StartU - runStartU; var qy = StartV - runStartV;
        var runFraction = Cross(qx, qy, sx, sy) / denominator;
        var strokeFraction = Cross(qx, qy, rx, ry) / denominator;
        const double tolerance = 1e-9;
        if (!double.IsFinite(runFraction) || !double.IsFinite(strokeFraction)) throw new ArgumentException("Invalid projected stroke intersection.");
        if (runFraction < -tolerance || runFraction > 1 + tolerance || strokeFraction < -tolerance || strokeFraction > 1 + tolerance) return false;
        fraction = Math.Clamp(runFraction, 0, 1);
        return true;
    }
    private static double Cross(double ax, double ay, double bx, double by) => ax * by - ay * bx;
}

// View-local crop polygon and section/elevation depth interval.
public static class BomCutCrop
{
    public static bool InDepth(double depth, double minimum, double maximum, bool farClip)
    {
        if (!double.IsFinite(depth) || !double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum > maximum)
            throw new ArgumentException("Invalid cut-view depth bounds.");
        return depth <= maximum + 1e-7 && (!farClip || depth >= minimum - 1e-7);
    }
    public static bool Contains(IReadOnlyList<RoutePoint> polygon, RoutePoint point)
    {
        if (polygon.Count < 3 || polygon.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)) ||
            !double.IsFinite(point.X) || !double.IsFinite(point.Y)) throw new ArgumentException("Invalid cut-view crop polygon.");
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[j]; var b = polygon[i];
            var dx = b.X - a.X; var dy = b.Y - a.Y; var length = Math.Sqrt(dx * dx + dy * dy);
            if (length > 0 && Math.Abs(dx * (point.Y - a.Y) - dy * (point.X - a.X)) <= 1e-7 * length &&
                point.X >= Math.Min(a.X, b.X) - 1e-7 && point.X <= Math.Max(a.X, b.X) + 1e-7 &&
                point.Y >= Math.Min(a.Y, b.Y) - 1e-7 && point.Y <= Math.Max(a.Y, b.Y) + 1e-7) return true;
            if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }
}
