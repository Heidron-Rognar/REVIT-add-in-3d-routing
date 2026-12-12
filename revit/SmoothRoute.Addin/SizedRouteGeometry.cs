namespace SmoothRoute;

// Revit-independent preparation for routes with a size captured for each clicked leg.
// A change in size must survive straight-run normalization: it is a fitting location,
// not a redundant collinear point. Changes at bends need a separate straight leg.
public sealed record SizedRoute(IReadOnlyList<RoutePoint> Points, IReadOnlyList<RouteSizeSpec> Sizes);

public static class SizedRouteGeometry
{
    public static SizedRoute Normalize(IReadOnlyList<RoutePoint> points, IReadOnlyList<RouteSizeSpec> sizes, double minimumLength)
    {
        if (points is null || sizes is null || sizes.Count != points.Count - 1)
            throw new ArgumentException("A size is required for each route segment.");
        // Validate every original click, including short legs and reversals, before merging.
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
            var same = SizeTransition.Same(resultSizes[^1], sizes[i]);
            if (!same && dot < 1 - 1e-10)
                throw new ArgumentException("A size change needs a straight junction. Add a straight leg for the reducer before turning.");
            if (same && dot >= 1 - 1e-10)
                resultPoints[^1] = c;
            else
            {
                resultPoints.Add(c);
                resultSizes.Add(sizes[i]);
            }
        }
        return new SizedRoute(resultPoints.AsReadOnly(), resultSizes.AsReadOnly());
    }
}
