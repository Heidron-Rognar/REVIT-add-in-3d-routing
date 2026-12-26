namespace SmoothRoute;

// Revit-independent settings for Auto Dimension: the dimension style name, its
// font family and font size (millimetres, the Revit paper-size convention), the
// MEP categories to detect, the X/Y axes to dimension and the view scope. The
// window edits this model; the builder applies it to the document. Validation
// lives here so the headless core tests cover the same rules the UI enforces.
public sealed class AutoDimensionSettings
{
    public const string DefaultStyleName = "SmoothRoute Auto Dimension";
    public const string DefaultFontFamily = "Segoe UI";
    public const double DefaultFontSizeMm = 2.5;
    public const double MinFontSizeMm = 0.5;
    public const double MaxFontSizeMm = 50;
    public const int MaxStyleNameLength = 100;

    public string StyleName { get; set; } = DefaultStyleName;
    public string FontFamily { get; set; } = DefaultFontFamily;
    public double FontSizeMm { get; set; } = DefaultFontSizeMm;

    public bool IncludeDucts { get; set; } = true;
    public bool IncludeDuctFittings { get; set; } = true;
    public bool IncludeDuctAccessories { get; set; } = true;
    public bool IncludePipes { get; set; } = true;
    public bool IncludePipeFittings { get; set; } = true;
    public bool IncludePipeAccessories { get; set; } = true;

    public bool DimensionX { get; set; } = true;
    public bool DimensionY { get; set; } = true;

    // False = active plan view only; true = every plan view in the project.
    public bool AllPlanViews { get; set; }

    public bool AnyCategory => IncludeDucts || IncludeDuctFittings || IncludeDuctAccessories
        || IncludePipes || IncludePipeFittings || IncludePipeAccessories;

    public AutoDimensionSettings Clone() => new()
    {
        StyleName = StyleName,
        FontFamily = FontFamily,
        FontSizeMm = FontSizeMm,
        IncludeDucts = IncludeDucts,
        IncludeDuctFittings = IncludeDuctFittings,
        IncludeDuctAccessories = IncludeDuctAccessories,
        IncludePipes = IncludePipes,
        IncludePipeFittings = IncludePipeFittings,
        IncludePipeAccessories = IncludePipeAccessories,
        DimensionX = DimensionX,
        DimensionY = DimensionY,
        AllPlanViews = AllPlanViews
    };

    // Returns a user-facing reason when the settings cannot be applied, or null
    // when they are valid. The window shows this inline and disables Create.
    public string? Validate()
    {
        var name = (StyleName ?? string.Empty).Trim();
        if (name.Length == 0) return "Enter a name for the dimension style.";
        if (name.Length > MaxStyleNameLength)
            return $"The style name must be at most {MaxStyleNameLength} characters.";
        if (name.IndexOfAny(new[] { '\n', '\r', '\0' }) >= 0)
            return "The style name cannot contain line breaks.";
        if (string.IsNullOrWhiteSpace(FontFamily))
            return "Choose a font for the dimension text.";
        if (!double.IsFinite(FontSizeMm) || FontSizeMm < MinFontSizeMm || FontSizeMm > MaxFontSizeMm)
            return $"Font size must be between {MinFontSizeMm} and {MaxFontSizeMm} mm.";
        if (!AnyCategory) return "Select at least one element type to dimension.";
        if (!DimensionX && !DimensionY) return "Select at least one dimension direction (X or Y).";
        return null;
    }

    // The builder creates numeric suffixes when the requested name is already
    // in use. Recognize only that naming scheme when looking for a prior run's
    // reusable style; do not adopt an unrelated user type by a loose name match.
    internal static bool IsStyleNameOrGeneratedSuffix(string? candidateName, string requestedName)
    {
        if (string.IsNullOrWhiteSpace(requestedName)) return false;
        requestedName = requestedName.Trim();
        if (string.Equals(candidateName, requestedName, StringComparison.OrdinalIgnoreCase)) return true;
        if (candidateName is null) return false;
        var prefix = requestedName + " ";
        if (!candidateName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var suffix = candidateName[prefix.Length..];
        return suffix.Length > 0 && suffix.All(character => character >= '0' && character <= '9');
    }

    // Revit stores text sizes in internal units (feet); the UI works in mm.
    public static double MmToFeet(double mm) => mm / 304.8;
}
