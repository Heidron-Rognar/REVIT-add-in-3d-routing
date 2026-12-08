namespace SmoothRoute;

// How much straight a bend needs on each side before Revit can seat a fitting.
//   - Pipe / Duct: socket/flanged elbows take roughly one run size per side -> `max(100, 2 * size)`.
//   - Conduit: standard electrical conduit sweep elbows have a 4x-6x diameter bend radius (minimum
//     ~100 mm on 1/2" EMT/RMC per NEC Chapter 9 Table 2 and Revit's conduit lookup tables), so two
//     back-to-back 90° sweeps need `2 * R` plus a straight stub (`~2.4 * R`, floor 250 mm).
public static class SuggestionFitRoom
{
    public const double FloorMm = 100;
    public const double ConduitFloorMm = 250;

    public static double ConduitBendRadiusMm(double diameterMm) =>
        !double.IsFinite(diameterMm) || diameterMm <= 0
            ? FloorMm
            : Math.Max(FloorMm, 4.5 * diameterMm);

    // `rectangular` is true for ducts; pipes and conduits are round, so the diameter is the size.
    public static double MinimumLegMm(bool rectangular, double diameterMm, double widthMm, double heightMm, bool isConduit = false)
    {
        if (isConduit)
            return Math.Max(ConduitFloorMm, Math.Round(2.4 * ConduitBendRadiusMm(diameterMm) / 10) * 10);
        var outer = rectangular ? Math.Max(widthMm, heightMm) : diameterMm;
        if (!double.IsFinite(outer) || outer <= 0) return FloorMm;
        return Math.Max(FloorMm, Math.Round(2 * outer / 10) * 10);
    }

    // Tighter fallback leg for closely spaced conduits: two 45° sweep bends consume only
    // `2 * R * tan(22.5°) = 0.83 * R` of tangent (`~1.2 * R` with a straight stub).
    public static double TightConduitLegMm(double diameterMm) =>
        Math.Max(150, Math.Round(1.2 * ConduitBendRadiusMm(diameterMm) / 10) * 10);

    // Conduit `MinimumLegMm` already spans two full sweep radii, so an open-end conduit lead needs
    // `1.0 * minimumLegMm` (and `1.5 *` off a conduit tee), whereas pipe/duct socket legs double.
    public static double LeadMm(double minimumLegMm, bool isConduit, bool isEnd) =>
        !isConduit
            ? 2 * minimumLegMm
            : isEnd
                ? minimumLegMm
                : Math.Round(1.5 * minimumLegMm / 10) * 10;
}
