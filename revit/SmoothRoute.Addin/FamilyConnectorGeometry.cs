namespace SmoothRoute;

public static class FamilyConnectorGeometry
{
    // A direct finish has to approach along the family's outward connector axis.
    // Add a route point/elbow first for an offset/angled approach; never move the family.
    public static void ValidateApproach(RoutePoint point, RoutePoint outward, RoutePoint previous, double minimumMm)
    {
        if (new[] { point.X, point.Y, point.Z, outward.X, outward.Y, outward.Z, previous.X, previous.Y, previous.Z, minimumMm }.Any(v => !double.IsFinite(v)) || minimumMm <= 0)
            throw new ArgumentException("Family connector approach requires finite coordinates and a positive minimum length.");
        var direction = ViewportGeometry.Subtract(previous, point);
        var length = RouteGeometry.Distance(point, previous); var normal = RouteGeometry.Distance(new(0, 0, 0), outward);
        if (!double.IsFinite(length) || !double.IsFinite(normal) || length < minimumMm || normal <= 1e-12 ||
            ViewportGeometry.Dot(ViewportGeometry.Scale(direction, 1 / length), ViewportGeometry.Scale(outward, 1 / normal)) < 1 - 1e-6)
            throw new ArgumentException("Approach the family connector straight along its outward arrow. Add/undo a route point to line up first; no automatic dogleg, reducer or family move is performed.");
    }
}
