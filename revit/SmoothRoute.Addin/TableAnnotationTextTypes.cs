using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;

namespace SmoothRoute;

// TextNote font family and color belong to the type, not FormattedText. Duplicate
// the project default for each distinct cell style so other notes and the default
// type are never modified. The hash keeps Revit type names valid and deterministic.
internal sealed class TableAnnotationTextTypes
{
    private const string TypeNamePrefix = "SmoothRoute Table Text ";
    private readonly Document _document;
    private readonly TextNoteType _defaultType;
    private readonly double _scaleFactor;
    private readonly Dictionary<string, ElementId> _cache = new(StringComparer.Ordinal);

    public TableAnnotationTextTypes(Document document, double scaleFactor = 1.0)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        if (!double.IsFinite(scaleFactor) || scaleFactor < TableModel.MinScaleFactor || scaleFactor > TableModel.MaxScaleFactor)
            throw new ArgumentOutOfRangeException(nameof(scaleFactor));
        _scaleFactor = scaleFactor;
        DefaultTypeId = document.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
        if (DefaultTypeId == ElementId.InvalidElementId)
            throw new InvalidOperationException("The project has no default text note type.");
        _defaultType = document.GetElement(DefaultTypeId) as TextNoteType
            ?? throw new InvalidOperationException("The project's default text note type could not be read.");
    }

    public ElementId DefaultTypeId { get; }

    public ElementId GetTypeId(TableTextStyle? style)
    {
        if (style is null || style.IsLegacyDefault)
        {
            if (Math.Abs(_scaleFactor - 1.0) < 1e-9) return DefaultTypeId;
            const string defaultKey = "PROJECT_DEFAULT";
            if (_cache.TryGetValue(defaultKey, out var defaultCached)) return defaultCached;
            var defaultName = TypeNamePrefix + "Default Scale " + _scaleFactor.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            var defaultExisting = FindNamed(defaultName);
            if (defaultExisting is not null && MatchesScaledDefault(defaultExisting))
            {
                _cache[defaultKey] = defaultExisting.Id;
                return defaultExisting.Id;
            }
            var defaultType = _defaultType.Duplicate(UniqueName(defaultName)) as TextNoteType
                ?? throw new InvalidOperationException("Revit could not duplicate the project text type for table scaling.");
            SetScaledTextSize(defaultType);
            if (!MatchesScaledDefault(defaultType))
                throw new InvalidOperationException("Revit did not retain the scaled project text size.");
            _cache[defaultKey] = defaultType.Id;
            return defaultType.Id;
        }
        style.Validate();
        var key = style.CacheKey;
        if (_cache.TryGetValue(key, out var cached)) return cached;

        var baseName = TypeName(style, _scaleFactor);
        var existing = FindMatching(baseName, style);
        // Reuse only an exact match. A user type that happens to have the same
        // name is left untouched; a new unique duplicate is created instead.
        if (existing is not null)
        {
            _cache[key] = existing.Id;
            return existing.Id;
        }

        var name = UniqueName(baseName);
        var type = _defaultType.Duplicate(name) as TextNoteType
            ?? throw new InvalidOperationException("Revit could not duplicate the text note type for a cell style.");
        ApplyStyle(type, style);
        if (!Matches(type, style))
            throw new InvalidOperationException("Revit did not retain the requested text style. The font may be unavailable or was substituted; choose an installed font and try again.");
        _cache[key] = type.Id;
        return type.Id;
    }

    private TextNoteType? FindNamed(string name) => new FilteredElementCollector(_document)
        .OfClass(typeof(TextNoteType)).WhereElementIsElementType().Cast<TextNoteType>()
        .FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));

    private TextNoteType? FindMatching(string baseName, TableTextStyle style) => new FilteredElementCollector(_document)
        .OfClass(typeof(TextNoteType)).WhereElementIsElementType().Cast<TextNoteType>()
        .Where(candidate => string.Equals(candidate.Name, baseName, StringComparison.OrdinalIgnoreCase) ||
            candidate.Name.StartsWith(baseName + " ", StringComparison.OrdinalIgnoreCase))
        .FirstOrDefault(candidate => Matches(candidate, style));

    private string UniqueName(string baseName)
    {
        if (FindNamed(baseName) is null) return baseName;
        for (var suffix = 2; ; suffix++)
        {
            var candidate = baseName + " " + suffix;
            if (FindNamed(candidate) is null) return candidate;
        }
    }

    private static string TypeName(TableTextStyle style, double scaleFactor)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(style.CacheKey + "\u001f" + scaleFactor.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        return TypeNamePrefix + Convert.ToHexString(hash)[..16];
    }

    private void ApplyStyle(TextNoteType type, TableTextStyle style)
    {
        SetStringParameter(type, BuiltInParameter.TEXT_FONT, style.FontFamily);
        SetIntegerParameter(type, BuiltInParameter.LINE_COLOR, style.ToRevitColorParameterValue());
        SetFlag(type, BuiltInParameter.TEXT_STYLE_BOLD, style.Bold);
        SetFlag(type, BuiltInParameter.TEXT_STYLE_ITALIC, style.Italic);

        // Per-cell font size is relative to the editor default (14): keep each
        // generated type proportional to the project's default text size, then
        // apply the whole-table scale like every other generated type.
        SetScaledTextSize(type, style.FontSize / TableTextStyle.DefaultFontSize);
    }

    private bool MatchesScaledDefault(TextNoteType type)
    {
        try
        {
            var font = RequiredParameter(type, BuiltInParameter.TEXT_FONT);
            var color = RequiredParameter(type, BuiltInParameter.LINE_COLOR);
            var bold = RequiredParameter(type, BuiltInParameter.TEXT_STYLE_BOLD);
            var italic = RequiredParameter(type, BuiltInParameter.TEXT_STYLE_ITALIC);
            var size = RequiredParameter(type, BuiltInParameter.TEXT_SIZE);
            var defaultSize = RequiredParameter(_defaultType, BuiltInParameter.TEXT_SIZE);
            var defaultFont = RequiredParameter(_defaultType, BuiltInParameter.TEXT_FONT);
            var defaultColor = RequiredParameter(_defaultType, BuiltInParameter.LINE_COLOR);
            var defaultBold = RequiredParameter(_defaultType, BuiltInParameter.TEXT_STYLE_BOLD);
            var defaultItalic = RequiredParameter(_defaultType, BuiltInParameter.TEXT_STYLE_ITALIC);
            return font.AsString() == defaultFont.AsString() && color.AsInteger() == defaultColor.AsInteger()
                && ReadFlag(bold) == ReadFlag(defaultBold) && ReadFlag(italic) == ReadFlag(defaultItalic)
                && size.StorageType == StorageType.Double && defaultSize.StorageType == StorageType.Double
                && Math.Abs(size.AsDouble() - defaultSize.AsDouble() * _scaleFactor) < 1e-9;
        }
        catch (Exception) { return false; }
    }

    private void SetScaledTextSize(ElementType type, double fontSizeRelativeToDefault = 1)
    {
        var defaultSize = RequiredParameter(_defaultType, BuiltInParameter.TEXT_SIZE);
        var targetSize = RequiredParameter(type, BuiltInParameter.TEXT_SIZE);
        if (defaultSize.StorageType != StorageType.Double || targetSize.StorageType != StorageType.Double ||
            !targetSize.Set(defaultSize.AsDouble() * fontSizeRelativeToDefault * _scaleFactor))
            throw new InvalidOperationException("Revit could not set the scaled project text size.");
    }

    private bool Matches(TextNoteType type, TableTextStyle style)
    {
        try
        {
            var font = RequiredParameter(type, BuiltInParameter.TEXT_FONT);
            var color = RequiredParameter(type, BuiltInParameter.LINE_COLOR);
            var bold = RequiredParameter(type, BuiltInParameter.TEXT_STYLE_BOLD);
            var italic = RequiredParameter(type, BuiltInParameter.TEXT_STYLE_ITALIC);
            var size = RequiredParameter(type, BuiltInParameter.TEXT_SIZE);
            var defaultSize = RequiredParameter(_defaultType, BuiltInParameter.TEXT_SIZE);
            return string.Equals(font.AsString(), style.FontFamily, StringComparison.OrdinalIgnoreCase)
                && color.StorageType == StorageType.Integer
                && color.AsInteger() == style.ToRevitColorParameterValue()
                && ReadFlag(bold) == style.Bold && ReadFlag(italic) == style.Italic
                && size.StorageType == StorageType.Double && defaultSize.StorageType == StorageType.Double
                && Math.Abs(size.AsDouble() - defaultSize.AsDouble() * (style.FontSize / TableTextStyle.DefaultFontSize) * _scaleFactor) < 1e-9;
        }
        catch (Exception)
        {
            // Revit API parameter exceptions differ by version/storage type.
            // An unreadable candidate is simply not safe to reuse; a newly
            // created type is still required to pass this check explicitly.
            return false;
        }
    }

    private static bool ReadFlag(Parameter parameter) => parameter.StorageType switch
    {
        StorageType.Integer => parameter.AsInteger() != 0,
        StorageType.Double => Math.Abs(parameter.AsDouble()) > 0.5,
        _ => throw new InvalidOperationException("Revit text bold/italic is not numeric.")
    };

    private static Parameter RequiredParameter(Element element, BuiltInParameter id) =>
        element.get_Parameter(id) ?? throw new InvalidOperationException($"Revit text type has no {id} parameter.");

    private static void SetStringParameter(Element element, BuiltInParameter id, string value)
    {
        var parameter = RequiredParameter(element, id);
        if (parameter.StorageType != StorageType.String || !parameter.Set(value))
            throw new InvalidOperationException($"Revit rejected the text type {id} value.");
    }

    private static void SetIntegerParameter(Element element, BuiltInParameter id, int value)
    {
        var parameter = RequiredParameter(element, id);
        if (parameter.StorageType != StorageType.Integer || !parameter.Set(value))
            throw new InvalidOperationException($"Revit rejected the text type {id} value.");
    }

    private static void SetFlag(Element element, BuiltInParameter id, bool value)
    {
        var parameter = RequiredParameter(element, id);
        var accepted = parameter.StorageType switch
        {
            StorageType.Integer => parameter.Set(value ? 1 : 0),
            StorageType.Double => parameter.Set(value ? 1d : 0d),
            _ => throw new InvalidOperationException($"Revit text type {id} is not numeric.")
        };
        if (!accepted) throw new InvalidOperationException($"Revit rejected the text type {id} value.");
    }
}
