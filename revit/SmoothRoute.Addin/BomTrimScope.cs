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

// UI-independent line-span mapping. First/native-snap elevation is immutable;
// cursor Y never participates, even if the pointer is far above/below the guide.
public readonly record struct BomTrimLineSpan(double AnchorScreenX, double FeetPerPixel)
{
    public double WidthAt(double screenX)
    {
        if (!double.IsFinite(screenX) || !double.IsFinite(AnchorScreenX) || !double.IsFinite(FeetPerPixel) || FeetPerPixel <= 0)
            throw new ArgumentException("Invalid cut-line viewport mapping.");
        var width = (screenX - AnchorScreenX) * FeetPerPixel;
        if (!double.IsFinite(width)) throw new ArgumentException("Cut-line span exceeds the supported range.");
        return width;
    }
    public static RoutePoint Endpoint(RoutePoint first, RoutePoint viewRight, double width)
    {
        var norm = Math.Sqrt(viewRight.X * viewRight.X + viewRight.Y * viewRight.Y);
        if (!double.IsFinite(norm) || norm <= 1e-12 || !double.IsFinite(width) ||
            !double.IsFinite(first.X) || !double.IsFinite(first.Y) || !double.IsFinite(first.Z))
            throw new ArgumentException("Invalid horizontal cut-line geometry.");
        return new(first.X + viewRight.X / norm * width, first.Y + viewRight.Y / norm * width, first.Z);
    }
}
