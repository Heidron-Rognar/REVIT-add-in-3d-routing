namespace SmoothRoute;

// Revit-independent geometry for Auto Dimension. All coordinates are millimetres
// (RoutePoint), matching the other geometry files; the builder converts Revit
// internal units once at the boundary. A grid is classified by its plan
// direction: a grid running along Y measures X distances, a grid running along
// X measures Y distances. Slanted grids are measured where their line crosses
// the element's coordinate, so they still resolve to a nearest grid.
public readonly record struct AutoDimensionGridLine(RoutePoint Start, RoutePoint End, bool RunsAlongY)
{
    public double LengthMm => RouteGeometry.Distance(Start, End);
}

public static class AutoDimensionGeometry
{
    // A grid line must be a usable plan datum: finite, long enough to read, and
    // not vertical (a Z-running grid has no plan direction). Returns null when
    // the line cannot be classified.
    public static AutoDimensionGridLine? ClassifyGridLine(RoutePoint start, RoutePoint end)
    {
        if (!IsFinite(start) || !IsFinite(end)) return null;
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var dz = end.Z - start.Z;
        var planLength = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(planLength) || planLength < 1) return null;
        if (Math.Abs(dz) > planLength) return null; // Mostly vertical: no plan direction.
        return new AutoDimensionGridLine(start, end, Math.Abs(dy) >= Math.Abs(dx));
    }

    // Midpoint of a straight centerline (pipe/duct) or a location curve.
    public static RoutePoint CenterPoint(RoutePoint start, RoutePoint end) =>
        new((start.X + end.X) / 2, (start.Y + end.Y) / 2, (start.Z + end.Z) / 2);

    // Index of the grid whose line is nearest to the point along the measured
    // axis, or -1 when no grid qualifies. measureX=true considers only grids
    // running along Y (vertical grids); measureX=false only grids along X.
    public static int NearestGridIndex(RoutePoint point, IReadOnlyList<AutoDimensionGridLine> grids, bool measureX)
    {
        if (!IsFinite(point)) return -1;
        var best = -1;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < grids.Count; i++)
        {
            var grid = grids[i];
            if (grid.RunsAlongY != measureX) continue;
            var distance = AxisDistance(point, grid, measureX);
            if (double.IsFinite(distance) && distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return best;
    }

    // Point on the grid at the element's other plan coordinate. For an X
    // dimension this is the intersection with the horizontal line Y = point.Y;
    // for a Y dimension it is the intersection with X = point.X. Slanted grids
    // therefore still produce an axis-aligned dimension line.
    public static RoutePoint? GridPointAtAxis(RoutePoint point, AutoDimensionGridLine grid, bool measureX)
    {
        if (!IsFinite(point)) return null;
        var dx = grid.End.X - grid.Start.X;
        var dy = grid.End.Y - grid.Start.Y;
        if (measureX)
        {
            if (Math.Abs(dy) < 1e-12) return null;
            var t = (point.Y - grid.Start.Y) / dy;
            if (!double.IsFinite(t)) return null;
            return new RoutePoint(grid.Start.X + t * dx, point.Y, point.Z);
        }
        if (Math.Abs(dx) < 1e-12) return null;
        var s = (point.X - grid.Start.X) / dx;
        if (!double.IsFinite(s)) return null;
        return new RoutePoint(point.X, grid.Start.Y + s * dy, point.Z);
    }

    // Distance from the point to the grid line along the measured axis: the
    // absolute X difference for a vertical grid (line X evaluated at the
    // point's Y), the absolute Y difference for a horizontal grid.
    public static double AxisDistance(RoutePoint point, AutoDimensionGridLine grid, bool measureX)
    {
        var intersection = GridPointAtAxis(point, grid, measureX);
        if (intersection is not { } target) return double.PositiveInfinity;
        return measureX ? Math.Abs(point.X - target.X) : Math.Abs(point.Y - target.Y);
    }

    private static bool IsFinite(RoutePoint point) =>
        double.IsFinite(point.X) && double.IsFinite(point.Y) && double.IsFinite(point.Z);
}
