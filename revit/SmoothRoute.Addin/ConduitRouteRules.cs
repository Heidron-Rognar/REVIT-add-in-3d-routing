namespace SmoothRoute;

// Revit-free fitting capabilities of a ConduitType, read from `ConduitType.IsWithFitting` and its
// `RBS_CURVETYPE_DEFAULT_*` type parameters (`BEND`, `UNION`, `TEE`). Unlike pipes and ducts,
// Revit conduits do not store fittings in `RoutingPreferenceManager`, and "Conduit without
// Fittings" has a sweep Bend family only (no Coupling/Union and no Tee).
public readonly record struct ConduitTypeCapabilities(
    bool IsConduit,
    bool IsWithFitting,
    bool HasBend,
    bool HasUnion,
    bool HasTee);

public static class ConduitRouteRules
{
    private const double CollinearTolerance = 1e-4;

    // Filters auto-suggested routes against what Revit's Conduit API can physically join:
    //   - Middle splits require a Tee family (`Conduit with Fittings` with `Tee` assigned).
    //   - Any turn (at start, interior, or target open end) requires a Bend family.
    //   - A 2-point straight `[start, end]` join, or arriving collinearly into a target open end,
    //     calls `NewUnionFitting` in Revit and therefore requires a Union/Coupling family;
    //     `Conduit without Fittings` (`HasUnion == false`) instead uses routes that lengthen the
    //     source conduit and land at 45° or 90° directly on the target open end via `NewElbowFitting`.
    public static bool IsCompatible(
        ConduitTypeCapabilities? start,
        bool startIsEnd,
        ConduitTypeCapabilities? end,
        bool endIsEnd,
        RoutePoint startOutward,
        RoutePoint endOutward,
        IReadOnlyList<RoutePoint> points)
    {
        if (points is null || points.Count < 2) return false;
        var hasStart = start is { IsConduit: true };
        var hasEnd = end is { IsConduit: true };
        if (!hasStart && !hasEnd) return true;

        if (!startIsEnd && start is { IsConduit: true, HasTee: false }) return false;
        if (!endIsEnd && end is { IsConduit: true, HasTee: false }) return false;

        var dirs = new List<RoutePoint>(points.Count - 1);
        for (var i = 1; i < points.Count; i++)
        {
            var delta = ViewportGeometry.Subtract(points[i], points[i - 1]);
            var len = RouteGeometry.Distance(new RoutePoint(0, 0, 0), delta);
            if (!double.IsFinite(len) || len <= 1e-6) return false;
            dirs.Add(ViewportGeometry.Scale(delta, 1 / len));
        }

        if (!TryUnit(startOutward, out var u0) || !TryUnit(endOutward, out var u1))
            return false;
        var inwardEnd = ViewportGeometry.Scale(u1, -1);

        var startTurn = startIsEnd && ViewportGeometry.Dot(dirs[0], u0) < 1 - CollinearTolerance;
        var endTurn = endIsEnd && ViewportGeometry.Dot(dirs[^1], inwardEnd) < 1 - CollinearTolerance;
        var interiorTurn = false;
        for (var i = 1; i < dirs.Count; i++)
        {
            if (ViewportGeometry.Dot(dirs[i - 1], dirs[i]) < 1 - CollinearTolerance)
            {
                interiorTurn = true;
                break;
            }
        }

        if ((startTurn || interiorTurn) && start is { IsConduit: true, HasBend: false })
            return false;
        if (endTurn && end is { IsConduit: true, HasBend: false })
            return false;

        // `RouteBuilder` lengthens an open-end source without a coupling whenever `points.Count >= 3`
        // and the first leg continues straight; a 2-point straight join needs `NewUnionFitting`.
        if (startIsEnd && !startTurn && points.Count == 2 && start is { IsConduit: true, HasUnion: false })
            return false;

        // Arriving collinearly into a target open end always calls `NewUnionFitting`.
        if (endIsEnd && !endTurn && end is { IsConduit: true, HasUnion: false })
            return false;

        return true;
    }

    private static bool TryUnit(RoutePoint v, out RoutePoint unit)
    {
        var len = RouteGeometry.Distance(new RoutePoint(0, 0, 0), v);
        if (!double.IsFinite(len) || len <= 1e-9) { unit = default; return false; }
        unit = ViewportGeometry.Scale(v, 1 / len);
        return true;
    }
}
