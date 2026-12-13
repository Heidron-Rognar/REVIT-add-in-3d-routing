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

// Read-only snapshot of one identified free native family port, captured by the
// start-from-family picker before the route options are chosen. Identity and
// geometry only; the live family/port are re-resolved by FamilyConnectorSource.
internal sealed record FamilyConnectorPick(
    ElementId OwnerId, int PortId, string FamilyName,
    XYZ Origin, XYZ Outward, XYZ BasisX, XYZ BasisY,
    ConnectorProfileType Shape, Domain FlowDomain,
    double DiameterMm, double WidthMm, double HeightMm,
    ElementId? AssignedSystemTypeId, string Classification)
{
    public bool IsPipe => FlowDomain == Domain.DomainPiping;
    public bool IsConduit => FlowDomain == Domain.DomainCableTrayConduit;
}

// Explicit start-only connection FROM one identified free native family port
// (for example an AHU pipe or duct outlet). Picking/snapshots are read-only;
// Join runs in RouteBuilder's route transaction. This mirrors
// FamilyConnectorDestination on the source side: direct ConnectTo for matching sizes,
// or a straight transition for different sizes, with before/after state verification.
internal sealed class FamilyConnectorSource : IRouteSource
{
    private readonly int _portId;
    private readonly BomTrimState _before;
    private readonly RouteOptions _options;
    private readonly double _minimumMm;
    public OpenEndSizing Sizing { get; }
    private readonly Dictionary<ElementId, XYZ> _segmentWidths = new();
    public ElementId OwnerId { get; }
    public ElementId SourceId => OwnerId;
    public bool IsPipe => _options.IsPipe;
    public bool IsConduit => _options.IsConduit;
    public XYZ Origin { get; }
    public XYZ Outward { get; }
    public XYZ RouteWidthAxis { get; }
    public ConnectorProfileType Shape { get; }
    public ElementId TypeId => _options.TypeId;
    public ElementId SystemTypeId => _options.SystemTypeId;
    public ElementId LevelId => _options.LevelId;
    public double DiameterMm { get; }
    public double WidthMm { get; }
    public double HeightMm { get; }
    public double ElevationMm { get; }
    // The first segment must leave along the connector axis, including for a transition.
    public XYZ? DraftOutward => Outward;
    public XYZ? PerpendicularAxis => null;
    public bool Allows45Branch => false;
    public string Label { get; }
    public string CommitDescription => "Connect the first segment to the selected family connector. A different size requires a reducer; the first segment must leave straight along the connector axis.";

    private FamilyConnectorSource(Document document, FamilyConnectorPick pick, RouteOptions options)
    {
        OwnerId = pick.OwnerId; _portId = pick.PortId; _options = options;
        Origin = pick.Origin; Outward = pick.Outward; Shape = pick.Shape;
        DiameterMm = pick.DiameterMm; WidthMm = pick.WidthMm; HeightMm = pick.HeightMm;
        Sizing = new OpenEndSizing(Shape == ConnectorProfileType.Round ? RouteSizeSpec.Round(DiameterMm) : RouteSizeSpec.Rectangular(WidthMm, HeightMm));
        RouteWidthAxis = Shape == ConnectorProfileType.Rectangular && Math.Abs(options.WidthMm - pick.WidthMm) > 0.001
            ? pick.BasisY : pick.BasisX;
        ValidateRouteOptions(document, options);
        var family = Resolve(document, OwnerId);
        ValidateSystem(Port(family), document, options);
        var level = document.GetElement(options.LevelId) as Level
            ?? throw new ArgumentException("The selected reference level is no longer available.");
        ElevationMm = (Origin.Z - level.ProjectElevation) * 304.8;
        _minimumMm = Math.Max(3, document.Application.ShortCurveTolerance * 304.8 * 1.01);
        _before = ReadState(family);
        var systemName = options.IsConduit ? "" : " · system \"" + (document.GetElement(options.SystemTypeId)?.Name ?? options.SystemTypeId.Value.ToString()) + "\"";
        Label = $"START ← FAMILY {pick.FamilyName} · ID {OwnerId.Value} · connector {_portId}{systemName} · straight connection";
    }

    public static FamilyConnectorSource Create(Document document, FamilyConnectorPick pick, RouteOptions options) =>
        new(document, pick, options);

    public static FamilyConnectorPick? Pick(UIDocument ui, Reference? picked = null)
    {
        var reference = picked ?? ui.Selection.PickObject(ObjectType.Element, new FamilyFilter(),
            "Pick a native MEP FAMILY whose free outlet you want to start from. Then select its exact connector from the list. Esc cancels.");
        var family = Resolve(ui.Document, reference.ElementId);
        var ports = family.MEPModel!.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End && !c.IsConnected &&
                c.Shape is ConnectorProfileType.Round or ConnectorProfileType.Rectangular &&
                c.Domain is Domain.DomainPiping or Domain.DomainHvac or Domain.DomainCableTrayConduit &&
                (c.Domain == Domain.DomainHvac || c.Shape == ConnectorProfileType.Round)).Take(65).ToArray();
        if (ports.Length == 0) throw new ArgumentException("This family has no free physical end connector to start from. Electrical circuit/logical, occupied, oval and linked connectors are not supported. To extend or branch a run, pick the pipe, duct or conduit itself instead of a fitting.");
        if (ports.Length > 64) throw new ArgumentException("This family has more than 64 eligible ports; choose a simpler native family.");
        // Capture all labels before showing WPF; event handlers have no Revit calls.
        var choices = ports.OrderBy(c => c.Origin.DistanceTo(reference.GlobalPoint)).Select(c => new PortChoice(c.Id, ConnectorProfiles.Describe(c) + FormattableString.Invariant($" · XYZ mm=({c.Origin.X * 304.8:0.##}, {c.Origin.Y * 304.8:0.##}, {c.Origin.Z * 304.8:0.##}) · outward=({c.CoordinateSystem.BasisZ.X:0.######}, {c.CoordinateSystem.BasisZ.Y:0.######}, {c.CoordinateSystem.BasisZ.Z:0.######})"))).ToArray();
        // A single eligible port is unambiguous: skip the list and keep the
        // smart-start flow at one pick. Multiple ports stay an explicit choice.
        PortChoice selected;
        if (choices.Length == 1) selected = choices[0];
        else
        {
            var list = new ListBox { ItemsSource = choices, DisplayMemberPath = nameof(PortChoice.Label), SelectedIndex = 0, Margin = new Thickness(12), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var root = new DockPanel();
            var instruction = new TextBlock { Text = "Choose the exact FREE family connector to START from. Category and initial size are inherited. In the 3D routing panel, choose a different next-leg size to use a reducer. The first segment must leave straight along the outward arrow.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
            DockPanel.SetDock(instruction, Dock.Top); root.Children.Add(instruction);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
            DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
            var window = new Window { Title = "SmoothRoute — choose starting family connector", Width = 840, Height = 360, MinWidth = 600, MinHeight = 260, Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var use = new Button { Content = "Use selected connector", Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(4), IsDefault = true };
            use.Click += (_, _) => { if (list.SelectedItem is PortChoice) window.DialogResult = true; }; buttons.Children.Add(use);
            buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(4) });
            root.Children.Add(list); _ = new WindowInteropHelper(window) { Owner = ui.Application.MainWindowHandle };
            if (window.ShowDialog() != true || list.SelectedItem is not PortChoice chosen) return null;
            selected = chosen;
        }
        var port = family.MEPModel!.ConnectorManager.Lookup(selected.Id) ?? throw new InvalidOperationException("The selected connector disappeared.");
        var isPipe = port.Domain == Domain.DomainPiping;
        var isConduit = port.Domain == Domain.DomainCableTrayConduit;
        if (!isPipe && !isConduit && port.Domain != Domain.DomainHvac)
            throw new ArgumentException("The selected physical connector has an unsupported route domain.");
        if ((isPipe || isConduit) && port.Shape != ConnectorProfileType.Round)
            throw new ArgumentException("Pipe and conduit starts require a round family connector; no transition is added.");
        var assigned = port.MEPSystem is { } system ? system.GetTypeId() : (ElementId?)null;
        return new FamilyConnectorPick(family.Id, port.Id, family.Name, port.Origin,
            port.CoordinateSystem.BasisZ, port.CoordinateSystem.BasisX, port.CoordinateSystem.BasisY,
            port.Shape, port.Domain,
            port.Shape == ConnectorProfileType.Round ? port.Radius * 2 * 304.8 : Math.Max(port.Width, port.Height) * 304.8,
            port.Shape == ConnectorProfileType.Rectangular ? port.Width * 304.8 : 0,
            port.Shape == ConnectorProfileType.Rectangular ? port.Height * 304.8 : 0,
            assigned, isConduit ? "" : isPipe ? port.PipeSystemType.ToString() : port.DuctSystemType.ToString());
    }

    public void ValidateRouteOptions(Document document, RouteOptions options)
    {
        if (options.IsPipe != _options.IsPipe || options.IsConduit != _options.IsConduit)
            throw new ArgumentException("The route category changed. Cancel and repick the family start.");
        // The system type is checked against the live family port in ValidateSystem,
        // so a different route option cannot quietly reclassify the equipment.
        if (options.IsConduit ? document.GetElement(options.TypeId) is not ConduitType : options.IsPipe ? document.GetElement(options.TypeId) is not PipeType : document.GetElement(options.TypeId) is not DuctType)
            throw new ArgumentException("Select a native pipe/duct/conduit type before starting from a family.");
        if (!options.IsPipe && !options.IsConduit && document.GetElement(options.TypeId) is DuctType duct && duct.Shape != Shape)
            throw new ArgumentException("The duct type and family connector must have the same profile; no transition is added.");
        // The family opening remains immutable. A different route size is represented by
        // a real transition fitting at the start; RouteBuilder only permits that fitting
        // on the initial straight segment, before any direction change.
        if ((options.IsPipe || options.IsConduit) && Shape != ConnectorProfileType.Round)
            throw new ArgumentException("Pipe and conduit family starts require a round connector.");
        if (Shape == ConnectorProfileType.Rectangular &&
            (options.WidthMm <= 0 || options.HeightMm <= 0))
            throw new ArgumentException("The route duct must have a valid rectangular size.");
    }

    public void Validate(Document document)
    {
        var family = Resolve(document, OwnerId); var port = Port(family);
        if (port.IsConnected) throw new InvalidOperationException("The selected family connector is occupied. Cancel and repick a free port.");
        if (port.Origin.DistanceTo(Origin) > 1e-6 || port.CoordinateSystem.BasisZ.DotProduct(Outward) < 1 - 1e-8)
            throw new InvalidOperationException("The selected family connector moved or rotated. Cancel and select it again.");
        ValidateRouteOptions(document, _options);
        ValidateSystem(port, document, _options);
        // The full before/after ledger is read at Join/Verify, inside the route
        // transaction; Validate runs on a draft timer and must stay cheap.
    }

    public void ValidateDirection(XYZ nextPoint) =>
        FamilyConnectorGeometry.ValidateDeparture(Mm(Origin), V(Outward), Mm(nextPoint), _minimumMm);

    public void PrepareSegment(Document document, MEPCurve segment, MEPCurve? previousSegment)
    {
        if (IsPipe || IsConduit) return;
        if (segment is not Duct duct) throw new InvalidOperationException("A duct family source requires duct route segments.");
        document.Regenerate();
        if (Shape == ConnectorProfileType.Round) return;
        var line = (Line)((LocationCurve)duct.Location).Curve;
        var fromTangent = Outward; var width = RouteWidthAxis;
        if (previousSegment is Duct previous)
        {
            var oldLine = (Line)((LocationCurve)previous.Location).Curve;
            fromTangent = oldLine.Direction;
            width = Ends(previous).OrderBy(c => c.Origin.DistanceTo(oldLine.GetEndPoint(1))).First().CoordinateSystem.BasisX;
        }
        var desired = DuctGeometry.TransportWidth(V(width), V(fromTangent), V(line.Direction));
        var actual = Ends(duct).OrderBy(c => c.Origin.DistanceTo(line.GetEndPoint(0))).First().CoordinateSystem.BasisX;
        var angle = DuctGeometry.RollAngle(V(actual), desired, V(line.Direction));
        if (Math.Abs(angle) > 1e-8)
        {
            // Rotate only this newly-created, not-yet-connected segment, never the family.
            ElementTransformUtils.RotateElement(document, duct.Id, line, angle);
            document.Regenerate();
            line = (Line)((LocationCurve)duct.Location).Curve;
        }
        var aligned = Ends(duct).OrderBy(c => c.Origin.DistanceTo(line.GetEndPoint(0))).First().CoordinateSystem.BasisX;
        if (Math.Abs(ViewportGeometry.Dot(V(aligned), desired)) < 1 - 1e-6)
            throw new InvalidOperationException("Could not preserve the rectangular duct's width-axis orientation.");
        _segmentWidths[duct.Id] = new XYZ(desired.X, desired.Y, desired.Z);
    }

    public void VerifySegment(MEPCurve segment)
    {
        if (IsConduit && segment is not Conduit) throw new InvalidOperationException("A conduit family source cannot contain pipe or duct segments.");
        if (IsPipe && segment is not Pipe) throw new InvalidOperationException("A pipe family source cannot contain duct or conduit segments.");
        if (!IsPipe && !IsConduit && segment is not Duct) throw new InvalidOperationException("A duct family source cannot contain pipe or conduit segments.");
        if (segment.GetTypeId() != TypeId) throw new InvalidOperationException("A route segment changed its native type. All changes will be rolled back.");
        if (!IsConduit)
        {
            var parameter = segment.get_Parameter(IsPipe ? BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM : BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM);
            if (parameter?.AsElementId() != SystemTypeId) throw new InvalidOperationException("Connecting the family changed a route segment's system type.");
        }
        if (!IsPipe && !IsConduit && ((Duct)segment).ReferenceLevel?.Id != LevelId)
            throw new InvalidOperationException("A route duct changed its reference level. All changes will be rolled back.");
        // Per-leg sizes are checked by RouteBuilder against the accepted draft.
        if (!IsPipe && !IsConduit && Shape == ConnectorProfileType.Rectangular &&
            (!_segmentWidths.TryGetValue(segment.Id, out var width) ||
             Ends(segment).Any(c => Math.Abs(c.CoordinateSystem.BasisX.DotProduct(width)) < 1 - 1e-6)))
            throw new InvalidOperationException("A fitting rotated a rectangular route segment away from its inherited width-axis orientation.");
    }

    public ElementId Join(Document document, MEPCurve firstSegment, XYZ nextPoint)
    {
        Validate(document); ValidateDirection(nextPoint);
        var family = Resolve(document, OwnerId); var port = Port(family);
        CheckState(family, _before); // Fail closed before the first model edit.
        var end = firstSegment.ConnectorManager.Connectors.Cast<Connector>().SingleOrDefault(c => c.ConnectorType == ConnectorType.End && !c.IsConnected && c.Origin.DistanceTo(Origin) < 1e-6)
            ?? throw new InvalidOperationException("The route has no free start connector at the family connector.");
        if (port.CoordinateSystem.BasisZ.DotProduct(end.CoordinateSystem.BasisZ) > -1 + 1e-6)
            throw new InvalidOperationException("Family and route connector directions do not align.");
        ElementId token;
        if (Sizing.RequiresTransition)
        {
            var fitting = document.Create.NewTransitionFitting(port, end)
                ?? throw new InvalidOperationException("Revit could not create a family connector reducer. Check the transition family and clearance.");
            token = fitting.Id;
        }
        else
        {
            if (!ConnectorProfiles.SameOpening(port, end)) throw new InvalidOperationException("Family and route openings do not match.");
            end.ConnectTo(port); token = OwnerId;
        }
        document.Regenerate();
        VerifyConnection(document, firstSegment, token);
        return token;
    }

    public void VerifyConnection(Document document, MEPCurve firstSegment, ElementId fittingId)
    {
        var family = Resolve(document, OwnerId); var port = Port(family);
        Connector connected;
        if (fittingId == OwnerId)
        {
            connected = Ends(firstSegment).SingleOrDefault(c => c.IsConnectedTo(port))
                ?? throw new InvalidOperationException("The family direct connection was lost.");
            if (!ConnectorProfiles.SameOpening(port, connected) || connected.Origin.DistanceTo(Origin) > 1e-6)
                throw new InvalidOperationException("The family direct connection changed.");
        }
        else
        {
            var fitting = document.GetElement(fittingId) as FamilyInstance;
            var ports = fitting?.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
                .Where(c => c.ConnectorType == ConnectorType.End).ToList()
                ?? throw new InvalidOperationException("The family reducer was lost.");
            if (ports.Count != 2) throw new InvalidOperationException("The family reducer has unexpected ports.");
            connected = ports.SingleOrDefault(c => c.IsConnectedTo(port))
                ?? throw new InvalidOperationException("The reducer is not connected to the family.");
            var routePort = ports.SingleOrDefault(c => Ends(firstSegment).Any(e => c.IsConnectedTo(e) && ConnectorProfiles.SameOpening(c, e)));
            if (!ConnectorProfiles.SameOpening(port, connected) || routePort is null || routePort.Id == connected.Id)
                throw new InvalidOperationException("The family reducer openings do not match the family and route.");
        }
        ValidateSystem(port, document, _options);
        var expected = _before with { Connections = _before.Connections.Append(new BomTrimLink(connected.Owner.Id.Value, BomTrimStateReader.LinkPorts(port, connected))).ToArray() };
        CheckState(family, expected);
    }

    private void CheckProfile(Connector connector)
    {
        var domain = IsConduit ? Domain.DomainCableTrayConduit : IsPipe ? Domain.DomainPiping : Domain.DomainHvac;
        // Rectangular W/H may be inherited swapped (the route width axis is rolled
        // to match); the physical opening must still be the same size.
        var fits = Shape == ConnectorProfileType.Round
            ? FamilyConnectorGeometry.SameRound(connector.Radius * 2 * 304.8, DiameterMm)
            : FamilyConnectorGeometry.SameRectangle(connector.Width * 304.8, connector.Height * 304.8, WidthMm, HeightMm);
        if (connector.Domain != domain || connector.Shape != Shape || !fits)
            throw new InvalidOperationException(FormattableString.Invariant($"Native route profile changed. Expected {Shape}, diameter={DiameterMm:0.######} mm, W/H={WidthMm:0.######}/{HeightMm:0.######} mm. Actual: ") + ConnectorProfiles.Describe(connector));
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
                StorageType.Double => p.AsDouble().ToString("R", CultureInfo.InvariantCulture), StorageType.Integer => p.AsInteger().ToString("R", CultureInfo.InvariantCulture),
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
    private static List<Connector> Ends(MEPCurve curve)
    {
        var ends = curve.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End).ToList();
        if (ends.Count != 2) throw new InvalidOperationException("A new route segment must have exactly two end connectors.");
        return ends;
    }
    private sealed class FamilyFilter : ISelectionFilter
    {
        public bool AllowElement(Element e) => e is FamilyInstance f && f.MEPModel?.ConnectorManager is not null;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
    private sealed record PortChoice(int Id, string Label);
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint V(XYZ p) => new(p.X, p.Y, p.Z);
}
