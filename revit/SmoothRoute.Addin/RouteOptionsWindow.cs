using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Control = System.Windows.Controls.Control;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Electrical;

namespace SmoothRoute;

public sealed record RouteOptions(bool IsPipe, ElementId TypeId, ElementId SystemTypeId,
    ElementId LevelId, double ElevationMm, double DiameterMm, double WidthMm, double HeightMm,
    IReadOnlyList<RoutePoint>? Offsets, bool UsePlaneRouting = false, bool IsConduit = false)
{
    public string CategoryName => IsConduit ? "conduit" : IsPipe ? "pipe" : "duct";
    internal RouteSizeSpec SizeFor(bool round) => round
        ? RouteSizeSpec.Round(DiameterMm) : RouteSizeSpec.Rectangular(WidthMm, HeightMm);
    internal RouteOptions WithSize(RouteSizeSpec size) => size.IsRound
        ? this with { DiameterMm = size.DiameterMm }
        : this with { WidthMm = size.WidthMm, HeightMm = size.HeightMm };
}

internal sealed class RouteOptionsWindow : Window
{
    private sealed record Choice(ElementId Id, string Name);
    private readonly Document _document;
    private readonly ExistingPipeConnection? _source;
    private readonly FamilyConnectorPick? _familyPick;
    private readonly bool _useViewport;
    private readonly ComboBox _kind = new();
    private readonly ComboBox _type = new();
    private readonly ComboBox _system = new();
    private readonly ComboBox _level = new();
    private readonly ComboBox _mode = new();
    private readonly TextBox _elevation = new() { Text = "1000" };
    private readonly TextBox _diameter = new() { Text = "100" };
    private readonly TextBox _width = new() { Text = "400" };
    private readonly TextBox _height = new() { Text = "200" };
    private readonly TextBox _offsets = new()
    {
        Text = "0, 0, 0\n3000, 0, 0\n3000, 3000, 0\n3000, 3000, 1500",
        AcceptsReturn = true, Height = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    public RouteOptions? Options { get; private set; }

    public RouteOptionsWindow(Document document, ExistingPipeConnection? source = null, bool useViewport = false, FamilyConnectorPick? familyPick = null)
    {
        _document = document;
        _source = source; _useViewport = useViewport; _familyPick = familyPick;
        Title = familyPick is not null ? "SmoothRoute — Start from Family Connector"
            : useViewport ? "SmoothRoute — New 3D Route" : source is null ? "SmoothRoute — Create Route" : "SmoothRoute — Extend Existing Pipe";
        Width = 540;
        Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        var content = new StackPanel { Margin = new Thickness(20) };
        Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        content.Children.Add(new TextBlock
        {
            Text = familyPick is not null
                ? $"Start the route directly from the free family connector on “{familyPick.FamilyName}”. Category, system and connector size are inherited and locked; the first segment leaves straight along the connector's outward arrow. No fitting, reducer, elbow or family move is added. Choose the segment type and reference level, then click the first route point beyond the connector."
                : useViewport
                ? "Start a new standalone 3D route directly in the Revit viewport. Choose its properties, then click the start on the horizontal plane at the selected level plus offset. No existing pipe is required; choose 3D Routing → Connect to an open pipe / duct / conduit end (or Mid-run branch — pipes follow Tee/Tap preference) for an existing connection."
                : source is null
                ? "Create a standalone pipe, duct or conduit route. To connect to an existing pipe, use the Extend Pipe ribbon command."
                : "Extend the selected open pipe end. Type, system, level, diameter and start position are inherited and locked. No tees, reducers or automatic obstacle avoidance.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
        });
        _kind.ItemsSource = new[] { "Pipe", "Duct", "Conduit" };
        _kind.SelectedIndex = 0;
        Add(content, "Route category", _kind);
        Add(content, "Segment type", _type);
        Add(content, "System type", _system);
        Add(content, "Reference level", _level);
        Add(content, "Start elevation above reference level (mm)", _elevation);
        Add(content, "Pipe / conduit / round duct diameter (mm)", _diameter);
        Add(content, "Rectangular / oval duct width (mm)", _width);
        Add(content, "Rectangular / oval duct height (mm)", _height);
        _mode.ItemsSource = new[] { "Pick horizontal route points", "3D XYZ offsets from one picked anchor", "Tab plane routing pad (XY / XZ / YZ)" };
        _mode.SelectedIndex = 2;
        if (!useViewport)
        {
            Add(content, "Route input", _mode);
            Add(content, "3D mode: X, Y, Z offsets in mm; one row per point; first row 0, 0, 0", _offsets);
        }
        _offsets.IsEnabled = false;
        _mode.SelectionChanged += (_, _) => _offsets.IsEnabled = _mode.SelectedIndex == 1;
        content.Children.Add(new TextBlock
        {
            Text = useViewport
                ? "No native work plane or existing element selection is needed. First click places the start at the chosen level + offset (not an object snap or connection). Then Tab cycles XY/XZ/YZ; Tab + Space selects 45° planes. Hold Space to pan; hold Space + Shift and middle-drag to orbit. Create commits clicked points immediately, without another confirmation. Duct wireframes are nominal circular guides, not exact rectangular/oval profile previews."
                : "XYZ uses Revit's internal model axes, not screen axes or shared coordinates. " +
                   (source is null
                       ? "Picks require an active work plane. Picked Z is replaced by the selected level elevation plus the start offset. "
                       : "The exact source connector is point 1. Horizontal picks use its elevation; 3D offsets use it as the anchor without another pick. ") +
                   "Horizontal mode needs an active work plane. Esc after two total points finishes the route. " +
                   "The Tab routing pad is a separate focused window, not Revit viewport routing. Tab cycles planes there; Tab then N/S/E/W/U/D locks internal-axis directions (not Project/True North). Revit selection Tab is unchanged.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10)
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(6) };
        var create = new Button { Content = "Continue", IsDefault = true, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(6) };
        create.Click += (_, _) => Accept();
        buttons.Children.Add(cancel);
        buttons.Children.Add(create);
        content.Children.Add(buttons);
        _level.ItemsSource = new FilteredElementCollector(document).OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(x => x.ProjectElevation).Select(x => new Choice(x.Id, x.Name)).ToList();
        _level.DisplayMemberPath = nameof(Choice.Name);
        _level.SelectedIndex = 0;
        if (document.ActiveView.GenLevel is { } activeLevel)
            _level.SelectedItem = ((IEnumerable<Choice>)_level.ItemsSource).FirstOrDefault(x => x.Id == activeLevel.Id) ?? _level.SelectedItem;
        _kind.SelectionChanged += (_, _) => LoadTypes();
        LoadTypes();
        if (source is not null)
        {
            Select(_type, source.TypeId);
            Select(_system, source.SystemTypeId);
            Select(_level, source.LevelId);
            _diameter.Text = source.DiameterMm.ToString("R", CultureInfo.InvariantCulture);
            _elevation.Text = source.ElevationMm.ToString("R", CultureInfo.InvariantCulture);
            foreach (var field in new Control[] { _kind, _type, _system, _level, _diameter, _elevation, _width, _height })
                field.IsEnabled = false;
        }
        if (familyPick is not null)
        {
            // Inherit the outlet's category and exact size; only native type and
            // reference level stay choosable (the type must match the profile).
            _kind.SelectedIndex = familyPick.IsPipe ? 0 : familyPick.IsConduit ? 2 : 1;
            _kind.IsEnabled = false;
            if (familyPick.AssignedSystemTypeId is { } assigned && ((IEnumerable<Choice>)_system.ItemsSource).Any(x => x.Id == assigned))
                Select(_system, assigned);
            _system.IsEnabled = false;
            _diameter.Text = familyPick.DiameterMm.ToString("R", CultureInfo.InvariantCulture);
            _width.Text = familyPick.WidthMm.ToString("R", CultureInfo.InvariantCulture);
            _height.Text = familyPick.HeightMm.ToString("R", CultureInfo.InvariantCulture);
            void ShowFamilyElevation()
            {
                if (_level.SelectedItem is Choice choice && document.GetElement(choice.Id) is Level pickedLevel)
                    _elevation.Text = ((familyPick.Origin.Z - pickedLevel.ProjectElevation) * 304.8).ToString("R", CultureInfo.InvariantCulture);
            }
            ShowFamilyElevation();
            _level.SelectionChanged += (_, _) => ShowFamilyElevation();
            foreach (var field in new Control[] { _diameter, _width, _height, _elevation })
                field.IsEnabled = false;
        }
    }

    private static void Select(ComboBox combo, ElementId id)
    {
        combo.SelectedItem = ((IEnumerable<Choice>)combo.ItemsSource).FirstOrDefault(choice => choice.Id == id);
    }

    private static void Add(System.Windows.Controls.Panel panel, string label, Control control)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 3), TextWrapping = TextWrapping.Wrap });
        control.MinHeight = 26;
        panel.Children.Add(control);
    }

    private void LoadTypes()
    {
        var pipe = _kind.SelectedIndex == 0;
        var conduit = _kind.SelectedIndex == 2;
        _type.ItemsSource = new FilteredElementCollector(_document)
            .OfClass(pipe ? typeof(PipeType) : conduit ? typeof(ConduitType) : typeof(DuctType)).Cast<Element>()
            .OrderBy(x => x.Name).Select(x => new Choice(x.Id, x.Name)).ToList();
        _system.ItemsSource = conduit ? new List<Choice> { new(ElementId.InvalidElementId, "Not applicable — conduit has no system type") }
            : new FilteredElementCollector(_document)
                .OfClass(pipe ? typeof(PipingSystemType) : typeof(MechanicalSystemType)).Cast<Element>()
                .OrderBy(x => x.Name).Select(x => new Choice(x.Id, x.Name)).ToList();
        _system.IsEnabled = !conduit;
        if (conduit && _diameter.Text == "100") _diameter.Text = "25";
        foreach (var combo in new[] { _type, _system })
        {
            combo.DisplayMemberPath = nameof(Choice.Name);
            combo.SelectedIndex = 0;
        }
        _width.IsEnabled = _height.IsEnabled = !pipe && !conduit;
    }

    private void Accept()
    {
        try
        {
            if (_type.SelectedItem is not Choice type || _system.SelectedItem is not Choice system || _level.SelectedItem is not Choice level)
                throw new ArgumentException("This project needs a reference level, a segment type and a matching system type. Load/create them first.");
            var pipe = _kind.SelectedIndex == 0;
            var conduit = _kind.SelectedIndex == 2;
            Options = new RouteOptions(pipe, type.Id, system.Id, level.Id,
                _source?.ElevationMm ?? ReadNumber(_elevation, "Start elevation", -1_000_000, 1_000_000),
                _source?.DiameterMm ?? RouteSizeInput.ReadDimension(_diameter.Text, "Diameter"),
                pipe || conduit ? 400 : RouteSizeInput.ReadDimension(_width.Text, "Width"),
                pipe || conduit ? 200 : RouteSizeInput.ReadDimension(_height.Text, "Height"),
                !_useViewport && _mode.SelectedIndex == 1 ? RouteGeometry.ParseOffsets(_offsets.Text) : null, !_useViewport && _mode.SelectedIndex == 2, IsConduit: conduit);
            if (_source is not null)
                Options = Options with { IsPipe = true, TypeId = _source.TypeId, SystemTypeId = _source.SystemTypeId,
                    LevelId = _source.LevelId, ElevationMm = _source.ElevationMm, DiameterMm = _source.DiameterMm };
            if (_familyPick is { } pick)
            {
                if (_document.GetElement(type.Id) is DuctType ductType && !pipe && !conduit && ductType.Shape != pick.Shape)
                    throw new ArgumentException("Choose a duct type with the same profile as the family connector; no transition is inserted.");
                if (_document.GetElement(level.Id) is not Level familyLevel)
                    throw new ArgumentException("Select a reference level for the family start.");
                if (!pick.IsConduit && pick.AssignedSystemTypeId is { } assignedId && Options.SystemTypeId != assignedId)
                    throw new ArgumentException("This family connector is locked to its assigned system type. If that type is not offered, cancel and repick the start.");
                Options = Options with { IsPipe = pick.IsPipe, IsConduit = pick.IsConduit,
                    SystemTypeId = pick.IsConduit ? Options.SystemTypeId : pick.AssignedSystemTypeId ?? Options.SystemTypeId,
                    ElevationMm = (pick.Origin.Z - familyLevel.ProjectElevation) * 304.8,
                    DiameterMm = pick.DiameterMm, WidthMm = pick.WidthMm, HeightMm = pick.HeightMm };
            }
            DialogResult = true;
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(this, ex.Message, "Check route settings", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static double ReadNumber(TextBox field, string name, double min, double max)
    {
        if (!double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value) || value < min || value > max)
            throw new ArgumentException($"{name} must be between {min} and {max} mm. Use a decimal point, not a comma.");
        return value;
    }
}
