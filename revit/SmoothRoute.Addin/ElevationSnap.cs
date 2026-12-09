namespace SmoothRoute;

public readonly record struct ElevationTarget(string Label, double ZMm);

// Pure elevation snapping helper. Picks the nearest target Z within tolerance.
public static class ElevationSnap
{
    public static bool TrySnap(double zMm, IReadOnlyList<ElevationTarget> targets, double toleranceMm,
        out double snappedZMm, out ElevationTarget? target)
    {
        snappedZMm = zMm;
        target = null;
        if (!double.IsFinite(zMm) || !double.IsFinite(toleranceMm) || toleranceMm < 0 || targets is null)
            return false;
        var bestDist = double.MaxValue;
        foreach (var t in targets)
        {
            if (!double.IsFinite(t.ZMm) || string.IsNullOrWhiteSpace(t.Label)) continue;
            var dist = Math.Abs(t.ZMm - zMm);
            if (dist <= toleranceMm && dist < bestDist)
            {
                bestDist = dist;
                snappedZMm = t.ZMm;
                target = t;
            }
        }
        return target is not null;
    }

    public static RoutePoint Apply(RoutePoint point, IReadOnlyList<ElevationTarget> targets, double toleranceMm,
        out ElevationTarget? target)
    {
        if (TrySnap(point.Z, targets, toleranceMm, out var z, out target))
            return new RoutePoint(point.X, point.Y, z);
        return point;
    }
}
