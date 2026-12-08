using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

// Explicit finish-only connection to ONE identified free native family port.
// Picking/snapshots are read-only; Join runs in RouteBuilder's route transaction.
internal sealed class FamilyConnectorDestination
{
    private readonly int _portId;
    private readonly BomTrimState _before;
    private readonly RouteOptions _options;
    public ElementId OwnerId { get; }
    public XYZ Point { get; }
    public XYZ Outward { get; }
    public XYZ RouteWidthAxis { get; }
    public ConnectorProfileType Shape { get; }
    public double Width { get; }
    public double Height { get; }
    public double Diameter { get; }
    public string Label { get; }
    private FamilyConnectorDestination(FamilyInstance family, Connector port, RouteOptions options)
    {
        OwnerId = family.Id; _portId = port.Id; _options = options;
        Point = port.Origin; Outward = port.CoordinateSystem.BasisZ; Shape = port.Shape;
        Width = Shape == ConnectorProfileType.Rectangular ? port.Width : 0;
        Height = Shape == ConnectorProfileType.Rectangular ? port.Height : 0;
        Diameter = Shape == ConnectorProfileType.Round ? port.Radius * 2 : 0;
        RouteWidthAxis = Shape == ConnectorProfileType.Rectangular && Math.Abs(options.WidthMm - Width * 304.8) > 0.001
            ? port.CoordinateSystem.BasisY : port.CoordinateSystem.BasisX;
        ValidateRouteOptions(family.Document, options);
        ValidateSystem(port, family.Document, options);
        _before = ReadState(family);
        Label = $"FINISH → FAMILY {family.Name} · ID {OwnerId.Value} · connector {_portId} · direct connection";
    }
    public static FamilyConnectorDestination Pick(UIDocument ui, RouteOptions options, XYZ previous, ElementId? excluded)
    {
        var reference = ui.Selection.PickObject(ObjectType.Element, new FamilyFilter(excluded),
            "Pick a native MEP FAMILY near the desired free connector. Then select its exact connector from the list. Esc keeps your draft.");
        var family = Resolve(ui.Document, reference.ElementId);
        var domain = options.IsConduit ? Domain.DomainCableTrayConduit : options.IsPipe ? Domain.DomainPiping : Domain.DomainHvac;
        var ports = family.MEPModel!.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End && c.Domain == domain && !c.IsConnected &&
                c.Shape is ConnectorProfileType.Round or ConnectorProfileType.Rectangular).Take(65).ToArray();
        if (ports.Length == 0) throw new ArgumentException("This family has no free physical end connector in your route's domain. Electrical circuit/logical, occupied, oval and linked connectors are not supported.");
        if (ports.Length > 64) throw new ArgumentException("This family has more than 64 eligible ports; choose a simpler native family.");
        // Capture all labels before showing WPF; event handlers have no Revit calls.
        var choices = ports.OrderBy(c => c.Origin.DistanceTo(reference.GlobalPoint)).Select(c => new PortChoice(c.Id, ConnectorProfiles.Describe(c) + FormattableString.Invariant($" · XYZ mm=({c.Origin.X * 304.8:0.##}, {c.Origin.Y * 304.8:0.##}, {c.Origin.Z * 304.8:0.##}) · outward=({c.CoordinateSystem.BasisZ.X:0.######}, {c.CoordinateSystem.BasisZ.Y:0.######}, {c.CoordinateSystem.BasisZ.Z:0.######})"))).ToArray();
        var list = new ListBox { ItemsSource = choices, DisplayMemberPath = nameof(PortChoice.Label), SelectedIndex = 0, Margin = new Thickness(12), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var root = new DockPanel();
        var instruction = new TextBlock { Text = "Choose the exact FREE family connector. Size and system must match the route. The final leg must approach along its outward arrow. No family move, reducer or automatic elbow is added.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
        DockPanel.SetDock(instruction, Dock.Top); root.Children.Add(instruction);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        var window = new Window { Title = "SmoothRoute — choose family connector", Width = 840, Height = 360, MinWidth = 600, MinHeight = 260, Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var use = new Button { Content = "Use selected connector", Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(4), IsDefault = true };
        use.Click += (_, _) => { if (list.SelectedItem is PortChoice) window.DialogResult = true; }; buttons.Children.Add(use);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(4) });
        root.Children.Add(list); _ = new WindowInteropHelper(window) { Owner = ui.Application.MainWindowHandle };
        if (window.ShowDialog() != true || list.SelectedItem is not PortChoice selected) throw new System.OperationCanceledException();
        var port = family.MEPModel.ConnectorManager.Lookup(selected.Id) ?? throw new InvalidOperationException("The selected connector disappeared.");
        var destination = new FamilyConnectorDestination(family, port, options);
        destination.Validate(ui.Document, previous);
        return destination;
    }
    public void ValidateRouteOptions(Document document, RouteOptions options)
    {
        if (options.IsPipe != _options.IsPipe || options.IsConduit != _options.IsConduit || options.SystemTypeId != _options.SystemTypeId)
            throw new ArgumentException("The route category/system changed. Remove and repick the family finish.");
        if (options.IsConduit ? document.GetElement(options.TypeId) is not ConduitType : options.IsPipe ? document.GetElement(options.TypeId) is not PipeType : document.GetElement(options.TypeId) is not DuctType)
            throw new ArgumentException("Select a native pipe/duct/conduit type before snapping to a family.");
        if (!options.IsPipe && !options.IsConduit && document.GetElement(options.TypeId) is DuctType duct && duct.Shape != Shape)
            throw new ArgumentException("The duct type and family connector must have the same profile; no transition is added.");
        var matches = Shape == ConnectorProfileType.Round
            ? double.IsFinite(options.DiameterMm) && options.DiameterMm > 0 && Math.Abs(options.DiameterMm - Diameter * 304.8) <= 0.001
            : double.IsFinite(options.WidthMm) && double.IsFinite(options.HeightMm) && options.WidthMm > 0 && options.HeightMm > 0 &&
                ((Math.Abs(options.WidthMm - Width * 304.8) <= 0.001 && Math.Abs(options.HeightMm - Height * 304.8) <= 0.001) ||
                 (Math.Abs(options.WidthMm - Height * 304.8) <= 0.001 && Math.Abs(options.HeightMm - Width * 304.8) <= 0.001));
        if (!matches || ((options.IsPipe || options.IsConduit) && Shape != ConnectorProfileType.Round))
            throw new ArgumentException("Match your route's diameter or duct W/H to the selected family connector first. No reducer or family resize is inserted.");
    }
    public void Validate(Document document, XYZ previous)
    {
        var family = Resolve(document, OwnerId); var port = Port(family);
        if (port.IsConnected) throw new InvalidOperationException("The selected family connector is occupied. Remove the finish and repick a free port.");
        ValidateSystem(port, document, _options);
        CheckState(family, _before);
        FamilyConnectorGeometry.ValidateApproach(Mm(Point), V(Outward), Mm(previous), Math.Max(3, document.Application.ShortCurveTolerance * 304.8 * 1.01));
    }
    public ElementId Join(Document document, MEPCurve last, XYZ previous)
    {
        Validate(document, previous);
        var family = Resolve(document, OwnerId); var port = Port(family);
        var end = last.ConnectorManager.Connectors.Cast<Connector>().SingleOrDefault(c => c.ConnectorType == ConnectorType.End && !c.IsConnected && c.Origin.DistanceTo(Point) < 1e-6)
            ?? throw new InvalidOperationException("The route has no free endpoint at the family connector.");
        if (!ConnectorProfiles.SameOpening(port, end) || port.CoordinateSystem.BasisZ.DotProduct(end.CoordinateSystem.BasisZ) > -1 + 1e-6)
            throw new InvalidOperationException("Family/route openings do not align physically. Family: " + ConnectorProfiles.Describe(port) + ". Route: " + ConnectorProfiles.Describe(end));
        end.ConnectTo(port); document.Regenerate();
        Verify(document, last);
        return OwnerId; // connection token, not a claim that a new fitting was created
    }
    public void Verify(Document document, MEPCurve last)
    {
        var family = Resolve(document, OwnerId); var port = Port(family);
        var ends = last.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End && c.IsConnectedTo(port) && port.IsConnectedTo(c)).ToArray();
        if (ends.Length != 1 || !ConnectorProfiles.SameOpening(port, ends[0]) || ends[0].Origin.DistanceTo(Point) > 1e-6)
            throw new InvalidOperationException("The family finish did not retain the exact direct physical connection. No automatic intermediate fitting is accepted.");
        if (!_options.IsConduit)
        {
            var parameter = last.get_Parameter(_options.IsPipe ? BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM : BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM);
            if (parameter?.AsElementId() != _options.SystemTypeId) throw new InvalidOperationException("Connecting the family changed the route's system type.");
        }
        ValidateSystem(port, document, _options);
        var expected = _before with { Connections = _before.Connections.Append(new BomTrimLink(last.Id.Value, BomTrimStateReader.LinkPorts(port, ends[0]))).ToArray() };
        CheckState(family, expected);
    }
    private static void ValidateSystem(Connector port, Document document, RouteOptions options)
    {
        var domain = options.IsConduit ? Domain.DomainCableTrayConduit : options.IsPipe ? Domain.DomainPiping : Domain.DomainHvac;
        if (port.ConnectorType != ConnectorType.End || port.Domain != domain) throw new ArgumentException("The selected physical connector has the wrong route domain.");
        if (options.IsConduit) return; // physical conduit ports only, not electrical circuit connectors
        var assigned = port.MEPSystem;
        if (assigned is not null && assigned.GetTypeId() != options.SystemTypeId)
            throw new ArgumentException("The family connector already belongs to system \"" + (assigned.Name ?? "unnamed") +
                "\" of type \"" + (document.GetElement(assigned.GetTypeId())?.Name ?? "unknown") +
                "\", not to the route's type \"" + (document.GetElement(options.SystemTypeId)?.Name ?? "unknown") +
                "\". Disconnect the equipment from that system first, or route with that system type. No system settings are rewritten.");
        var expected = options.IsPipe ? (document.GetElement(options.SystemTypeId) as PipingSystemType)?.SystemClassification.ToString()
            : (document.GetElement(options.SystemTypeId) as MechanicalSystemType)?.SystemClassification.ToString();
        var actual = options.IsPipe ? port.PipeSystemType.ToString() : port.DuctSystemType.ToString();
        // An equipment port with no classification of its own adopts the route's one, so it is
        // accepted; a concrete different one is a genuine conflict and is refused.
        if (!FamilySystemMatch.Accepts(expected, actual))
            throw new ArgumentException(FormattableString.Invariant(
                $"Family connector classification {actual} does not match route classification {expected ?? "unavailable"}. ") +
                FamilySystemMatch.Explain(expected, actual) + " No system settings are rewritten.");
    }
    private static BomTrimState ReadState(FamilyInstance family)
    {
        if (!BomTrimStateReader.TryRead(family, out var state, out var reason, allowElectricalPorts: true, keepDetail: true) || state is null) throw new InvalidOperationException("Cannot safely snapshot this family: " + reason);
        var metadata = new List<string>();
        foreach (Parameter p in family.Parameters)
        {
            if (p.IsReadOnly || p.Id == new ElementId(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM) || p.Id == new ElementId(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)) continue;
            if (metadata.Count >= 4096) throw new InvalidOperationException("Family metadata exceeds the snapshot budget.");
            var value = p.StorageType switch
            {
                StorageType.Double => p.AsDouble().ToString("R", CultureInfo.InvariantCulture), StorageType.Integer => p.AsInteger().ToString(CultureInfo.InvariantCulture),
                StorageType.ElementId => p.AsElementId().Value.ToString(CultureInfo.InvariantCulture), StorageType.String => p.AsString() ?? "<null>", _ => "<none>"
            };
            metadata.Add($"{p.Id.Value}:{p.StorageType}:{p.HasValue}:{value.Length}:{value}");
        }
        // Read-only network values/system assignment may update when connected;
        // geometry, placement, materials, writable metadata and ALL other links may not.
        return state with { Parameters = string.Join("\n", metadata.OrderBy(s => s, StringComparer.Ordinal)) };
    }
    private static void CheckState(FamilyInstance family, BomTrimState expected)
    {
        if (!BomTrimStateCheck.Unchanged(expected, ReadState(family), new Dictionary<BomTrimLink, BomTrimLink>(), out var reason))
            throw new InvalidOperationException("Family changed beyond the selected port connection: " + reason);
    }
    private Connector Port(FamilyInstance family) => family.MEPModel!.ConnectorManager.Lookup(_portId) ?? throw new InvalidOperationException("The snapshotted family connector is missing.");
    private static FamilyInstance Resolve(Document document, ElementId id) => document.GetElement(id) is FamilyInstance f && f.MEPModel?.ConnectorManager is not null &&
        f.SuperComponent is null && f.GroupId == ElementId.InvalidElementId && f.AssemblyInstanceId == ElementId.InvalidElementId && f.DesignOption is null && !f.ViewSpecific ? f :
        throw new InvalidOperationException("Choose a native ungrouped MEP family instance with physical connectors, not a link/nested subelement or fabrication part.");
    private sealed class FamilyFilter(ElementId? excluded) : ISelectionFilter
    {
        public bool AllowElement(Element e) => e is FamilyInstance f && (excluded is null || e.Id != excluded) && f.MEPModel?.ConnectorManager is not null;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
    private sealed record PortChoice(int Id, string Label);
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint V(XYZ p) => new(p.X, p.Y, p.Z);
}
