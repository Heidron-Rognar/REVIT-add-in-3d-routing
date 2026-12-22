namespace SmoothRoute;

// Revit-independent preparation for routes with a size captured for each clicked leg.
// At a size-changing bend, insert a short straight reducer lead before the corner:
// old-size run -> reducer -> new-size straight -> elbow. The elbow therefore always
// sees equal sizes on its two sides.
public sealed record SizedRoute(IReadOnlyList<RoutePoint> Points, IReadOnlyList<RouteSizeSpec> Sizes);

public static class SizedRouteGeometry
{
    public static SizedRoute Normalize(IReadOnlyList<RoutePoint> points, IReadOnlyList<RouteSizeSpec> sizes, double minimumLength)
    {
        if (points is null || sizes is null || sizes.Count != points.Count - 1)
            throw new ArgumentException("A size is required for each route segment.");
        _ = RouteGeometry.Normalize(points, minimumLength);
        foreach (var size in sizes) SizeTransition.Validate(size, "segment");

        var resultPoints = new List<RoutePoint> { points[0], points[1] };
        var resultSizes = new List<RouteSizeSpec> { sizes[0] };
        for (var i = 1; i < sizes.Count; i++)
        {
            var a = resultPoints[^2]; var b = resultPoints[^1]; var c = points[i + 1];
            var ab = RouteGeometry.Distance(a, b); var bc = RouteGeometry.Distance(b, c);
            var dot = ((b.X - a.X) / ab) * ((c.X - b.X) / bc) +
                      ((b.Y - a.Y) / ab) * ((c.Y - b.Y) / bc) +
                      ((b.Z - a.Z) / ab) * ((c.Z - b.Z) / bc);
            var previous = resultSizes[^1]; var next = sizes[i];
            var changed = !SizeTransition.Same(previous, next);
            if (changed && dot < 1 - 1e-10)
            {
                // Keep enough straight for Revit to seat a reducer before the elbow.
                // This is a conservative planning clearance, not a guarantee: actual
                // fitting content and routing preferences are still checked at Create.
                var lead = Math.Max(minimumLength * 2, 2 * Math.Max(MaxDimension(previous), MaxDimension(next)));
                if (ab - lead < minimumLength)
                    throw new ArgumentException($"The size-change bend needs a reducer plus elbow, but its incoming straight is too short. Leave at least {lead + minimumLength:0.###} mm before the corner, or move the size change to a longer straight.");
                var ux = (b.X - a.X) / ab; var uy = (b.Y - a.Y) / ab; var uz = (b.Z - a.Z) / ab;
                // Small pipe fittings need more than that. Use it when the leg has room; never reject for it.
                if (previous.IsRound && next.IsRound) lead = Math.Max(lead, Math.Min(ReducerRoomMm(next, previous), ab / 2));
                resultPoints[^1] = new RoutePoint(b.X - ux * lead, b.Y - uy * lead, b.Z - uz * lead);
                resultPoints.Add(b);
                resultSizes.Add(next);
                resultPoints.Add(c);
                resultSizes.Add(next);
                continue;
            }
            if (!changed && dot >= 1 - 1e-10)
                resultPoints[^1] = c;
            else
            {
                resultPoints.Add(c);
                resultSizes.Add(next);
            }
        }
        return new SizedRoute(resultPoints.AsReadOnly(), resultSizes.AsReadOnly());
    }

    // Straight for a tee or 90° elbow of size `turn` plus a reducer to `other`. Covers the ASME B16.9
    // butt-weld reducers, tees and long-radius elbows (1.5 x size); Revit may shorten the pipe on either
    // side of a reducer. Still a planning clearance: the loaded families decide at Create.
    private static double ReducerRoomMm(RouteSizeSpec turn, RouteSizeSpec other) =>
        Math.Max(MaxDimension(turn), MaxDimension(other)) + 1.5 * MaxDimension(turn) + 50;

    // A tee, or an elbow out of an open end, whose first leg has another size. When Revit cannot join the
    // two sizes itself, that leg becomes: source-size starter -> reducer -> route size. StartLeadMm is the
    // starter; SeparateStartLegMm is the whole leg, with room again for the reducer and the next bend.
    public static double StartLeadMm(RouteSizeSpec source, RouteSizeSpec route) => ReducerRoomMm(source, route);
    public static double SeparateStartLegMm(RouteSizeSpec source, RouteSizeSpec route) => ReducerRoomMm(source, route) + ReducerRoomMm(route, source);

    private static double MaxDimension(RouteSizeSpec size) => size.IsRound
        ? size.DiameterMm
        : Math.Max(size.WidthMm, size.HeightMm);
}
