namespace SmoothRoute;

// A horizontal FINITE stroke in elevation/section coordinates. U is distance
// along the view's right vector. Depth is deliberately not an all-project plane:
// the Revit reader additionally enforces active-view visibility/crop/depth.
public readonly record struct BomCutStroke(double Elevation, double StartU, double EndU)
{
    public BomGapCut Gap => new(Elevation, BomGapCut.GapFeet);
    public void Validate()
    {
        Gap.Validate();
        if (!double.IsFinite(StartU) || !double.IsFinite(EndU) || Math.Abs(EndU - StartU) <= 1e-7)
            throw new ArgumentException("Draw a nonzero finite cutting line.");
    }
    public bool Crosses(double startZ, double endZ, double startU, double endU, out double fraction)
    {
        Validate(); fraction = 0;
        if (!double.IsFinite(startZ) || !double.IsFinite(endZ) || !double.IsFinite(startU) || !double.IsFinite(endU))
            throw new ArgumentException("Invalid projected straight-run coordinates.");
        // A coplanar/parallel run has no unique crossing; do not cut it arbitrarily.
        if (startZ == endZ) return false;
        fraction = (Elevation - startZ) / (endZ - startZ);
        if (!double.IsFinite(fraction)) throw new ArgumentException("Invalid stroke intersection.");
        if (fraction < 0 || fraction > 1) return false;
        var u = startU * (1 - fraction) + endU * fraction;
        return u >= Math.Min(StartU, EndU) - 1e-7 && u <= Math.Max(StartU, EndU) + 1e-7;
    }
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
