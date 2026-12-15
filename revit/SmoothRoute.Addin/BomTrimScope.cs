namespace SmoothRoute;

// Exact built-in category identities (enum names), NOT localized display names,
// family-name guesses or "has connectors" heuristics. A native Line location is
// also required by the reader, so curved runs cannot be deleted through this list.
public static class BomTrimScope
{
    private static readonly HashSet<string> Categories = new(StringComparer.Ordinal)
    {
        "OST_PipeCurves", "OST_DuctCurves", "OST_Conduit"
    };
    public static bool Includes(string? builtInCategory) => builtInCategory is not null && Categories.Contains(builtInCategory);
    public static bool IncludesNativeStraight(string? builtInCategory, bool nativeRun, bool lineLocation) =>
        Includes(builtInCategory) && nativeRun && lineLocation;
}

// UI-independent screen-to-view-plane mapping for the arbitrary-direction stroke.
public readonly record struct BomTrimScreenMapping(double AnchorScreenX, double AnchorScreenY, double FeetPerPixelX, double FeetPerPixelY)
{
    public RoutePoint ViewPointAt(double screenX, double screenY, double anchorU, double anchorV)
    {
        if (!double.IsFinite(screenX) || !double.IsFinite(screenY) || !double.IsFinite(AnchorScreenX) || !double.IsFinite(AnchorScreenY) ||
            !double.IsFinite(anchorU) || !double.IsFinite(anchorV) || !double.IsFinite(FeetPerPixelX) || !double.IsFinite(FeetPerPixelY) ||
            FeetPerPixelX <= 0 || FeetPerPixelY <= 0)
            throw new ArgumentException("Invalid cut-line viewport mapping.");
        return new(anchorU + (screenX - AnchorScreenX) * FeetPerPixelX,
            anchorV - (screenY - AnchorScreenY) * FeetPerPixelY, 0);
    }
}
