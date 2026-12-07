namespace SmoothRoute;

// Revit-free decision layer for the 45° wye pre-flight. Revit can only create a
// 45° lateral if the main pipe type's Junctions routing rules contain a fitting
// that actually leaves at 45°; otherwise NewTeeFitting substitutes a 90° tee.
// Reading that from the Revit API is only a name heuristic, so it is labelled as
// such: "learned" results from a real create always win, and no name hit is ever
// reported as confirmed. The post-Create verification remains the source of truth.
internal enum WyeAvailability { Confirmed, Likely, Unknown, Unavailable }

// What the pipe type offers: whether it has Junctions rules at all and the names
// of the configured junction families/types (symbol name + family name).
internal readonly record struct JunctionContent(bool HasJunctionRules, IReadOnlyList<string> FamilyNames);

internal static class JunctionContentAdvisor
{
    private static readonly string[] WyeMarkers = { "wye", "lateral", "45" };

    public static WyeAvailability SupportAt45(bool? learned, JunctionContent content)
    {
        if (learned is { } known) return known ? WyeAvailability.Confirmed : WyeAvailability.Unavailable;
        if (!content.HasJunctionRules) return WyeAvailability.Unavailable;
        return LooksAngled(content) ? WyeAvailability.Likely : WyeAvailability.Unknown;
    }

    // True when a configured junction family name suggests a 45° lateral. This is a
    // hint for the HUD only; it can never make a 45° branch "confirmed".
    public static bool LooksAngled(JunctionContent content) =>
        Names(content).Any(name => !string.IsNullOrWhiteSpace(name) &&
            WyeMarkers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase)));

    public static string? FirstAngledName(JunctionContent content) =>
        Names(content).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name) &&
            WyeMarkers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase)));

    public static string Describe(WyeAvailability availability, JunctionContent content) => availability switch
    {
        WyeAvailability.Confirmed => "45° wye: confirmed on this pipe type by an earlier successful branch.",
        WyeAvailability.Likely => $"45° wye: likely available (\"{Shorten(FirstAngledName(content))}\" in the pipe type's junction rules); the created angle is still verified.",
        WyeAvailability.Unknown => "45° wye: no wye/lateral-looking junction family in this pipe type — a 90° tee is the safe choice (a 45° attempt is still verified and rolled back if wrong).",
        _ => "45° wye: unavailable — this pipe type has no usable junction rules. Route 90° or add a wye/lateral family to the pipe type."
    };

    public static string ConsoleSummary(JunctionContent content) =>
        $"{Names(content).Distinct(StringComparer.OrdinalIgnoreCase).Count()} junction name(s), rules: {content.HasJunctionRules}";

    private static IEnumerable<string> Names(JunctionContent content) => content.FamilyNames ?? Array.Empty<string>();

    private static string Shorten(string? name) => string.IsNullOrWhiteSpace(name) ? "?" :
        name.Length <= 48 ? name.Trim() : name.Trim()[..45] + "…";
}

// Session-level, in-memory only: remembers what a real Create proved for each pipe
// type. No document, model or settings writes. Cleared with the Revit session.
internal static class WyeContentMemory
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, bool> Known = new();

    public static bool? Learned(long pipeTypeId) => Known.TryGetValue(pipeTypeId, out var value) ? value : null;

    public static void Record(long pipeTypeId, bool createdWye) => Known[pipeTypeId] = createdWye;

    public static void Clear() => Known.Clear();
}
