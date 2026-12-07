using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

// Dialog-free defaults for a smart-start family pick. The connector decides the
// route category, system classification and exact size; the project supplies a
// native type (last one actually used in this Revit session when it still fits,
// otherwise the first type with the right profile) and the nearest level.
// If nothing usable exists, the caller falls back to the explicit properties
// window instead of guessing silently.
internal static class RouteDefaults
{
    private static ElementId _pipeType = ElementId.InvalidElementId;
    private static ElementId _ductType = ElementId.InvalidElementId;
    private static ElementId _conduitType = ElementId.InvalidElementId;
    private static ElementId _pipeSystem = ElementId.InvalidElementId;
    private static ElementId _ductSystem = ElementId.InvalidElementId;

    // Called for every started viewport draft, so a type/system the user chose
    // in the properties window becomes the default for later equipment picks.
    public static void Remember(RouteOptions options)
    {
        if (options.IsConduit) { _conduitType = options.TypeId; return; }
        if (options.IsPipe) { _pipeType = options.TypeId; _pipeSystem = options.SystemTypeId; return; }
        _ductType = options.TypeId; _ductSystem = options.SystemTypeId;
    }

    public static RouteOptions ForFamily(Document document, FamilyConnectorPick pick)
    {
        var level = NearestLevel(document, pick.Origin.Z);
        var options = new RouteOptions(pick.IsPipe, DefaultType(document, pick), DefaultSystem(document, pick), level.Id,
            (pick.Origin.Z - level.ProjectElevation) * 304.8,
            pick.DiameterMm, pick.WidthMm, pick.HeightMm, null, IsConduit: pick.IsConduit);
        // Pre-flight through the same validators the session uses. Anything the
        // project cannot supply (no matching type/system) throws here, and the
        // command opens the properties window instead of starting a bad route.
        _ = FamilyConnectorSource.Create(document, pick, options);
        return options;
    }

    private static Level NearestLevel(Document document, double zFeet) =>
        new FilteredElementCollector(document).OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(level => Math.Abs(level.ProjectElevation - zFeet)).ThenBy(level => level.ProjectElevation)
            .FirstOrDefault() ?? throw new ArgumentException("This project has no reference level to start the route from.");

    private static ElementId DefaultType(Document document, FamilyConnectorPick pick)
    {
        if (pick.IsConduit)
            return UsableType(document, _conduitType, typeof(ConduitType), null) ?? FirstType(document, typeof(ConduitType), null);
        if (pick.IsPipe)
            return UsableType(document, _pipeType, typeof(PipeType), null) ?? FirstType(document, typeof(PipeType), null);
        return UsableType(document, _ductType, typeof(DuctType), pick.Shape) ?? FirstType(document, typeof(DuctType), pick.Shape);
    }

    private static ElementId? UsableType(Document document, ElementId id, Type kind, ConnectorProfileType? shape)
    {
        if (id == ElementId.InvalidElementId || document.GetElement(id) is not Element element || !kind.IsInstanceOfType(element))
            return null;
        return ProfileMatches(element, shape) ? id : null;
    }

    private static bool ProfileMatches(Element element, ConnectorProfileType? shape) =>
        shape is null || (element is DuctType duct && duct.Shape == shape);

    private static ElementId FirstType(Document document, Type kind, ConnectorProfileType? shape) =>
        new FilteredElementCollector(document).OfClass(kind).Cast<Element>()
            .Where(element => ProfileMatches(element, shape))
            .OrderBy(element => element.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault()?.Id
        ?? throw new ArgumentException(kind == typeof(DuctType)
            ? "No duct type with this connector's profile is loaded. Load one, or start a New Route to choose properties explicitly."
            : "No native " + (kind == typeof(PipeType) ? "pipe" : "conduit") + " type is loaded. Load one, or start a New Route to choose properties explicitly.");

    private static ElementId DefaultSystem(Document document, FamilyConnectorPick pick)
    {
        if (pick.IsConduit) return ElementId.InvalidElementId; // conduits have no piping/HVAC system type
        if (pick.AssignedSystemTypeId is { } assigned && UsableSystem(document, assigned, pick.IsPipe)) return assigned;
        var remembered = pick.IsPipe ? _pipeSystem : _ductSystem;
        if (remembered != ElementId.InvalidElementId && UsableSystem(document, remembered, pick.IsPipe) &&
            document.GetElement(remembered) is { } rememberedElement &&
            (pick.Classification is "Global" or "Fitting" || ClassificationOf(rememberedElement) == pick.Classification))
            return remembered;
        var match = SystemTypes(document, pick.IsPipe).FirstOrDefault(element => ClassificationOf(element) == pick.Classification);
        if (match is not null) return match.Id;
        // Global/Fitting ports accept any routing system; anything else is rejected
        // by the family-source pre-flight above and falls back to the window.
        return SystemTypes(document, pick.IsPipe).FirstOrDefault()?.Id
            ?? throw new ArgumentException("This project has no " + (pick.IsPipe ? "piping" : "HVAC") + " system type to route with.");
    }

    private static IEnumerable<Element> SystemTypes(Document document, bool pipe) =>
        new FilteredElementCollector(document).OfClass(pipe ? typeof(PipingSystemType) : typeof(MechanicalSystemType)).Cast<Element>()
            .OrderBy(element => element.Name, StringComparer.OrdinalIgnoreCase);

    private static bool UsableSystem(Document document, ElementId id, bool pipe) =>
        document.GetElement(id) is Element element && (pipe ? element is PipingSystemType : element is MechanicalSystemType);

    private static string ClassificationOf(Element element) =>
        (element as PipingSystemType)?.SystemClassification.ToString()
        ?? (element as MechanicalSystemType)?.SystemClassification.ToString() ?? "";
}
