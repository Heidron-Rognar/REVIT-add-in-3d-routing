namespace SmoothRoute;

public static class FamilyConnectorGeometry
{
    // Source departure is the mirror of the finish approach: the next point must
    // lie straight out from the connector along its outward axis. Kept as its own
    // entry point so source-first and finish-to-family wording/rules can diverge.
    public static void ValidateDeparture(RoutePoint point, RoutePoint outward, RoutePoint next, double minimumMm) =>
        Validate(point, outward, next, minimumMm,
            "Leave the family connector straight along its outward arrow. Add a route point first to turn; no automatic dogleg, reducer or family move is performed.");

    // Exact openings only, in millimetres: no reducer, transition or resize.
    // Rectangular W/H may be swapped because the route width axis is rolled to match.
    public static bool SameRound(double a, double b, double toleranceMm = 0.001) =>
        double.IsFinite(a) && double.IsFinite(b) && a > 0 && Math.Abs(a - b) <= toleranceMm;

    public static bool SameRectangle(double widthMm, double heightMm, double otherWidthMm, double otherHeightMm, double toleranceMm = 0.001) =>
        double.IsFinite(widthMm) && double.IsFinite(heightMm) && widthMm > 0 && heightMm > 0 &&
        ((Math.Abs(widthMm - otherWidthMm) <= toleranceMm && Math.Abs(heightMm - otherHeightMm) <= toleranceMm) ||
         (Math.Abs(widthMm - otherHeightMm) <= toleranceMm && Math.Abs(heightMm - otherWidthMm) <= toleranceMm));

    // A direct finish has to approach along the family's outward connector axis.
    // Add a route point/elbow first for an offset/angled approach; never move the family.
    public static void ValidateApproach(RoutePoint point, RoutePoint outward, RoutePoint previous, double minimumMm) =>
        Validate(point, outward, previous, minimumMm,
            "Approach the family connector straight along its outward arrow. Add/undo a route point to line up first; no automatic dogleg, reducer or family move is performed.");

    private static void Validate(RoutePoint point, RoutePoint outward, RoutePoint other, double minimumMm, string message)
    {
        if (new[] { point.X, point.Y, point.Z, outward.X, outward.Y, outward.Z, other.X, other.Y, other.Z, minimumMm }.Any(v => !double.IsFinite(v)) || minimumMm <= 0)
            throw new ArgumentException("Family connector approach requires finite coordinates and a positive minimum length.");
        var direction = ViewportGeometry.Subtract(other, point);
        var length = RouteGeometry.Distance(point, other); var normal = RouteGeometry.Distance(new(0, 0, 0), outward);
        if (!double.IsFinite(length) || !double.IsFinite(normal) || length < minimumMm || normal <= 1e-12 ||
            ViewportGeometry.Dot(ViewportGeometry.Scale(direction, 1 / length), ViewportGeometry.Scale(outward, 1 / normal)) < 1 - 1e-6)
            throw new ArgumentException(message);
    }
}
