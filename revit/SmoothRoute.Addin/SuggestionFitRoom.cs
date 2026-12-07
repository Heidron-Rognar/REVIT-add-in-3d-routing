namespace SmoothRoute;

// How much straight a bend needs on each side before Revit can seat a fitting. A socket elbow
// takes roughly its own diameter out of each leg, and Revit also needs a non-zero straight
// before and after it, so the floor is two sizes and never less than 100 mm. This is a rule of
// thumb, not a fitting solver: a long-radius, reducing or transition fitting can need more, and
// the post-Create verification still decides.
public static class SuggestionFitRoom
{
    public const double FloorMm = 100;

    // `rectangular` is true for ducts; pipes and conduits are round, so the diameter is the size.
    public static double MinimumLegMm(bool rectangular, double diameterMm, double widthMm, double heightMm)
    {
        var outer = rectangular ? Math.Max(widthMm, heightMm) : diameterMm;
        if (!double.IsFinite(outer) || outer <= 0) return FloorMm;
        return Math.Max(FloorMm, Math.Round(2 * outer / 10) * 10);
    }
}
