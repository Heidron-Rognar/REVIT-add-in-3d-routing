namespace SmoothRoute;

// Pure slope/elevation constraint helpers for 3D routing.
// All distances are millimetres; slope is percent (rise/run * 100).
public static class SlopeGeometry
{
    public const double MinPercent = -1000;
    public const double MaxPercent = 1000;

    public static double NormalizePercent(double percent)
    {
        if (!double.IsFinite(percent) || percent < MinPercent || percent > MaxPercent)
            throw new ArgumentException("Slope percent must be a finite value between -1000 and 1000.");
        return percent;
    }

    public static double HorizontalDistanceMm(RoutePoint a, RoutePoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var d = Math.Sqrt(dx * dx + dy * dy);
        return double.IsFinite(d) ? d : 0;
    }

    // Returns candidate with Z adjusted to match slope from anchor.
    // If horizontal distance is near zero, keeps candidate Z (vertical segment / no slope reference).
    public static RoutePoint ApplySlope(RoutePoint anchor, RoutePoint candidate, double slopePercent)
    {
        slopePercent = NormalizePercent(slopePercent);
        var run = HorizontalDistanceMm(anchor, candidate);
        if (run <= 1e-6) return candidate;
        var z = anchor.Z + run * (slopePercent / 100.0);
        return new RoutePoint(candidate.X, candidate.Y, z);
    }

    // Solves slope percent from two points. Returns 0 for vertical/no-run cases.
    public static double SlopePercent(RoutePoint from, RoutePoint to)
    {
        var run = HorizontalDistanceMm(from, to);
        if (run <= 1e-6) return 0;
        return (to.Z - from.Z) / run * 100.0;
    }

    // Snaps a slope percent to common increments when close.
    public static double SnapPercent(double percent, double increment)
    {
        percent = NormalizePercent(percent);
        if (!double.IsFinite(increment) || increment <= 0) return percent;
        return Math.Round(percent / increment, MidpointRounding.AwayFromZero) * increment;
    }

    public static string Describe(double percent)
    {
        percent = NormalizePercent(percent);
        var sign = percent > 0 ? "+" : string.Empty;
        return FormattableString.Invariant($"{sign}{percent:0.###}%");
    }
}
