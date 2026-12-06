using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

internal sealed record SystemFamilyChoice(long Id, string Name, string TypeName, bool BySystemType = false)
{
    public string Display => BySystemType ? $"System Type: {Name} — {TypeName} [type {Id}]" : $"Connected system: {Name} — {TypeName} [system {Id}]";
}
internal sealed record SystemFamilySnapshot(IReadOnlyList<SystemFamilyGroup> Groups, int Omitted)
{
    public int Count => Groups.Sum(g => g.Count);
}

internal static class SystemFamilyReader
{
    public const int MaximumMembers = 50000;
    public const int MaximumScanned = 200000;
    private static bool Supported(MEPSystem system) => system is PipingSystem or MechanicalSystem;

    public static IReadOnlyList<SystemFamilyChoice> SystemTypes(Document document)
    {
        using var piping = new FilteredElementCollector(document).OfClass(typeof(PipingSystemType));
        using var hvac = new FilteredElementCollector(document).OfClass(typeof(MechanicalSystemType));
        return piping.Cast<ElementType>().Select(t => new SystemFamilyChoice(t.Id.Value, t.Name, "Piping", true))
            .Concat(hvac.Cast<ElementType>().Select(t => new SystemFamilyChoice(t.Id.Value, t.Name, "HVAC", true)))
            .OrderBy(t => t.TypeName, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Id).ToArray();
    }

    public static SystemFamilySnapshot Read(Document document, SystemFamilyChoice scope) =>
        scope.BySystemType ? ReadSystemType(document, scope.Id) : Read(document, scope.Id);

    private static SystemFamilySnapshot ReadSystemType(Document document, long typeId)
    {
        if (document.GetElement(new ElementId(typeId)) is not (PipingSystemType or MechanicalSystemType))
            throw new InvalidOperationException("The selected native System Type no longer exists. Choose it again.");
        using var classes = new LogicalOrFilter(new ElementClassFilter(typeof(MEPCurve)), new ElementClassFilter(typeof(FamilyInstance)));
        using var collector = new FilteredElementCollector(document).WherePasses(classes).WhereElementIsNotElementType();
        var matches = new List<Element>(); var scanned = 0;
        foreach (var candidate in collector)
        {
            if (++scanned > MaximumScanned)
                throw new InvalidOperationException($"Project System Type filtering exceeds the {MaximumScanned:N0}-candidate scan budget. No partial result was produced. Use connected-system mode or a smaller project.");
            if (!SystemFamilyInventory.HasSystemType(typeId, AssignedSystemTypes(candidate))) continue;
            matches.Add(candidate);
            if (matches.Count > MaximumMembers)
                throw new InvalidOperationException($"The System Type filter exceeds {MaximumMembers:N0} matches. No partial count/selection was produced.");
        }
        return Snapshot(document, matches);
    }

    // Built-in type assignments can match even without a connected system instance.
    // Connector systems supplement family/equipment membership, including multi-system
    // equipment. No system-name/classification/custom-text matching or neighbor traversal.
    private static IEnumerable<long> AssignedSystemTypes(Element element)
    {
        foreach (var parameterId in new[] { BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM, BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM })
        {
            var parameter = element.get_Parameter(parameterId);
            if (parameter?.StorageType == StorageType.ElementId)
            {
                var id = parameter.AsElementId();
                if (element.Document.GetElement(id) is PipingSystemType or MechanicalSystemType) yield return id.Value;
            }
        }
        var manager = element is MEPCurve mep ? mep.ConnectorManager : (element as FamilyInstance)?.MEPModel?.ConnectorManager;
        if (manager is null) yield break;
        var count = 0;
        foreach (Connector connector in manager.Connectors)
        {
            if (++count > 1024) throw new InvalidOperationException($"Element {element.Id} exceeds the 1,024-connector budget. No partial result was produced.");
            if (connector.ConnectorType != ConnectorType.Logical && (connector.Domain is Domain.DomainPiping or Domain.DomainHvac) &&
                connector.MEPSystem is { } system && Supported(system)) yield return system.GetTypeId().Value;
        }
    }

    public static IReadOnlyList<SystemFamilyChoice> SystemsFor(Element seed)
    {
        var systems = new Dictionary<long, MEPSystem>();
        void Add(MEPSystem? system)
        {
            if (system is not null && Supported(system)) systems[system.Id.Value] = system;
        }
        if (seed is MEPSystem pickedSystem) Add(pickedSystem);
        if (seed is MEPCurve curve) Add(curve.MEPSystem);
        var manager = seed is MEPCurve mep ? mep.ConnectorManager : (seed as FamilyInstance)?.MEPModel?.ConnectorManager;
        if (manager is not null)
        {
            var count = 0;
            foreach (Connector connector in manager.Connectors)
            {
                if (++count > 1024) throw new InvalidOperationException("The seed has more than 1,024 connectors. Pick a pipe/duct on the desired system instead.");
                if (connector.ConnectorType != ConnectorType.Logical && (connector.Domain is Domain.DomainPiping or Domain.DomainHvac))
                    Add(connector.MEPSystem);
            }
        }
        return systems.Values.Select(s => new SystemFamilyChoice(s.Id.Value, s.Name,
                seed.Document.GetElement(s.GetTypeId())?.Name ?? "<no system type>"))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Id).ToArray();
    }

    public static SystemFamilySnapshot Read(Document document, long systemId)
    {
        var system = document.GetElement(new ElementId(systemId)) as MEPSystem;
        if (system is null || !Supported(system)) throw new InvalidOperationException("The selected piping/HVAC system no longer exists. Pick again.");
        var members = new Dictionary<long, Element>();
        void Add(Element? element)
        {
            if (element is null || element is ElementType or MEPSystem || !element.Document.Equals(document)) return;
            members[element.Id.Value] = element;
            if (members.Count > MaximumMembers)
                throw new InvalidOperationException($"The system exceeds {MaximumMembers:N0} members. No partial counts or selection were produced; use a smaller system.");
        }
        // Elements includes terminals; network sets include curves/fittings. Taking
        // their union avoids the common mistake of counting only system terminals.
        var terminals = system.Elements;
        if (terminals is not null) foreach (Element member in terminals) Add(member);
        var network = system switch
        {
            PipingSystem piping => piping.PipingNetwork,
            MechanicalSystem mechanical => mechanical.DuctNetwork,
            _ => null
        };
        if (network is not null) foreach (Element member in network) Add(member);
        Add(system.BaseEquipment);

        return Snapshot(document, members.Values);
    }
    private static SystemFamilySnapshot Snapshot(Document document, IEnumerable<Element> members)
    {
        var snapshots = new List<SystemFamilyMember>(); var omitted = 0;
        foreach (var member in members)
        {
            var type = document.GetElement(member.GetTypeId()) as ElementType;
            if (type is null || member.Category is null) { omitted++; continue; }
            snapshots.Add(new(member.Id.Value, type.Id.Value, member.Category.Name, type.FamilyName, type.Name, SystemFamilySizeReader.Read(member)));
        }
        return new(SystemFamilyInventory.Group(snapshots), omitted);
    }
    public static string Describe(Element seed)
    {
        var type = seed.Document.GetElement(seed.GetTypeId()) as ElementType;
        return $"Picked: {seed.Category?.Name ?? "<no category>"} · {type?.FamilyName ?? "<no family>"} · {type?.Name ?? seed.Name} [element {seed.Id}]";
    }
}
