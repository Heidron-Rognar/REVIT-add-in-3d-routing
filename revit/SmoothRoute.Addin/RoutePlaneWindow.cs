using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SmoothRoute;

// A focused WPF pad, NOT a hook into Revit's model-view Tab / selection handling.
// No document elements or work planes are changed while this window is open.
internal sealed class RoutePlaneWindow : Window
{
    private readonly Canvas _pad = new() { Background = new SolidColorBrush(Color.FromRgb(17, 30, 45)), Focusable = true, ClipToBounds = true, Cursor = Cursors.Cross };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8, 12, 8) };
    private readonly TextBlock _heading = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8, 12, 3) };
    private readonly TextBox _coordinates = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas"), FontSize = 12, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(10), Padding = new Thickness(8) };
    private readonly ComboBox _snap = new() { Width = 90, Margin = new Thickness(4), ItemsSource = new[] { 50d, 100d, 250d, 500d, 1000d }, SelectedIndex = 2 };
    private readonly CheckBox _ortho = new() { Content = "Ortho", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10) };
    private readonly Button _finish = new() { Content = "Finish route (Enter)", Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(4) };
    private readonly List<RoutePoint> _points = new() { new RoutePoint(0, 0, 0) };
    private readonly RoutePoint? _outward;
    private sealed record DirectionChoice(CompassDirection? Value, string Label);
    private readonly CompassShortcuts _compass = new();
    private readonly ComboBox _direction = new() { Width = 155, Margin = new Thickness(4) };
    private bool _syncingDirection;
    private RoutingPlane ActivePlane => _compass.Plane;
    private RoutePoint? _candidate;
    private double _scale = 0.065; // pixels per mm; wheel zooms, last point always at pad centre.
    private string _message = "Click the pad to add a point. Tab changes plane at the last point. Coordinates are offsets from the route anchor.";
    public IReadOnlyList<RoutePoint>? Offsets { get; private set; }

    public RoutePlaneWindow(RoutePoint? outward)
    {
        _outward = outward;
        Title = "SmoothRoute — Tab plane routing pad (not the Revit viewport)";
        Width = 1050; Height = 700; MinWidth = 760; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel(); Content = root;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        top.Children.Add(_heading);
        top.Children.Add(new TextBlock
        {
            Text = "Tab: cycle plane • Tab then N/S/E/W/U/D within 1.2s: internal-axis direction lock (repeat to release); Tab then F: free • Click: point • Backspace: undo point • Enter: finish • Esc: cancel • Wheel: zoom. " +
                   "Shortcuts apply only while the drawing pad is focused. Revit model-view Tab remains unchanged.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 3, 12, 8)
        });
        var controls = new WrapPanel { Margin = new Thickness(8, 0, 8, 8) };
        var cycle = new Button { Content = "Cycle plane (Tab)", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(4) };
        cycle.Click += (_, _) => SwitchPlane(false);
        controls.Children.Add(cycle);
        controls.Children.Add(new TextBlock { Text = "Snap (mm)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 2, 0) });
        controls.Children.Add(_snap); controls.Children.Add(_ortho);
        _direction.ItemsSource = new[] { new DirectionChoice(null, "Free direction") }
            .Concat(Enum.GetValues<CompassDirection>().Select(value => new DirectionChoice(value, CompassRouting.Label(value)))).ToList();
        _direction.DisplayMemberPath = nameof(DirectionChoice.Label);
        _direction.SelectedIndex = 0;
        controls.Children.Add(_direction);
        _direction.SelectionChanged += (_, _) =>
        {
            if (_syncingDirection || _direction.SelectedItem is not DirectionChoice choice) return;
            _compass.Select(choice.Value); DirectionChanged();
        };
        var undo = new Button { Content = "Undo point", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(4) };
        undo.Click += (_, _) => UndoPoint(); controls.Children.Add(undo); top.Children.Add(controls);
        var footer = new DockPanel { Margin = new Thickness(8) }; DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right); footer.Children.Add(buttons);
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(4) };
        buttons.Children.Add(cancel); buttons.Children.Add(_finish); _finish.Click += (_, _) => Finish();
        footer.Children.Add(_status);
        var coordinates = new DockPanel { Width = 230 }; DockPanel.SetDock(coordinates, Dock.Right); root.Children.Add(coordinates);
        var caption = new TextBlock { Text = "Accepted XYZ offsets (mm)\nInternal model axes, Z up", Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(caption, Dock.Top); coordinates.Children.Add(caption); coordinates.Children.Add(_coordinates);
        root.Children.Add(_pad);
        _pad.SizeChanged += (_, _) => Redraw();
        _pad.MouseMove += (_, e) => { _candidate = FromScreen(e.GetPosition(_pad)); Redraw(); };
        _pad.MouseLeave += (_, _) => { _candidate = null; Redraw(); };
        _pad.LostKeyboardFocus += (_, _) => _compass.CancelPrefix();
        _pad.MouseLeftButtonDown += (_, e) => { _compass.CancelPrefix(); _pad.Focus(); AddPoint(FromScreen(e.GetPosition(_pad))); e.Handled = true; };
        _pad.MouseWheel += (_, e) => { _scale = Math.Clamp(_scale * (e.Delta > 0 ? 1.2 : 1 / 1.2), 0.005, 1); _candidate = FromScreen(e.GetPosition(_pad)); Redraw(); e.Handled = true; };
        _snap.SelectionChanged += (_, _) => { _candidate = null; Redraw(); };
        _ortho.Checked += (_, _) => { _candidate = null; Redraw(); };
        _ortho.Unchecked += (_, _) => { _candidate = null; Redraw(); };
        PreviewKeyDown += (_, e) =>
        {
            // Leave ordinary keyboard traversal intact in buttons, checkboxes and lists.
            if (!_pad.IsKeyboardFocusWithin || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
            {
                _compass.CancelPrefix(); return;
            }
            if (e.IsRepeat)
            {
                if (e.Key is Key.Tab or Key.Enter or Key.Escape or Key.Back ||
                    ((int)e.Key >= (int)Key.A && (int)e.Key <= (int)Key.Z)) e.Handled = true;
                return;
            }
            if ((int)e.Key >= (int)Key.A && (int)e.Key <= (int)Key.Z)
            {
                var letter = (char)('A' + (int)e.Key - (int)Key.A);
                if (_compass.TryLetter(letter, Environment.TickCount64))
                {
                    e.Handled = true; DirectionChanged();
                }
                return;
            }
            if (e.Key is not (Key.Tab or Key.Enter or Key.Escape or Key.Back))
            {
                if (e.Key is not (Key.LeftShift or Key.RightShift)) _compass.CancelPrefix();
                return;
            }
            e.Handled = true;
            if (e.Key == Key.Tab) SwitchPlane(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), true);
            else
            {
                _compass.CancelPrefix();
                if (e.Key == Key.Enter) Finish();
                else if (e.Key == Key.Escape) DialogResult = false;
                else UndoPoint();
            }
        };
        Loaded += (_, _) => { _pad.Focus(); Redraw(); };
    }

    private RoutePoint FromScreen(Point point)
    {
        var anchor = _points[^1]; var (u, v) = PlaneRouting.Axes(ActivePlane);
        var values = new[] { anchor.X, anchor.Y, anchor.Z };
        values[u] += (point.X - _pad.ActualWidth / 2) / _scale;
        values[v] -= (point.Y - _pad.ActualHeight / 2) / _scale;
        var snapped = PlaneRouting.Constrain(new RoutePoint(values[0], values[1], values[2]), anchor, ActivePlane,
            (double)_snap.SelectedItem, _compass.Direction is null && _ortho.IsChecked == true);
        return _compass.Direction is { } direction ? CompassRouting.Constrain(snapped, anchor, direction) : snapped;
    }

    private Point ToScreen(RoutePoint point)
    {
        var anchor = _points[^1]; var (u, v) = PlaneRouting.Axes(ActivePlane);
        return new Point(_pad.ActualWidth / 2 + (PlaneRouting.Component(point, u) - PlaneRouting.Component(anchor, u)) * _scale,
            _pad.ActualHeight / 2 - (PlaneRouting.Component(point, v) - PlaneRouting.Component(anchor, v)) * _scale);
    }

    private void Validate(IReadOnlyList<RoutePoint> points)
    {
        if (points.Any(p => Math.Abs(p.X) > 100000 || Math.Abs(p.Y) > 100000 || Math.Abs(p.Z) > 100000))
            throw new ArgumentException("Keep pad offsets within ±100,000 mm. Use XYZ entry for larger routes.");
        var normalized = RouteGeometry.Normalize(points, 3);
        if (_outward is { } direction)
        {
            var first = normalized[1]; // First row is always the zero anchor.
            RouteGeometry.ClassifyStartConnection(direction, first);
        }
    }

    private void AddPoint(RoutePoint point)
    {
        try
        {
            Validate(_points.Append(point).ToList());
            _points.Add(point); _candidate = null; _message = "Point added. Tab changes plane through this point; Enter finishes.";
        }
        catch (ArgumentException ex) { _message = ex.Message; }
        Redraw();
    }

    private void SwitchPlane(bool reverse, bool armPrefix = false)
    {
        _compass.Cycle(reverse, Environment.TickCount64, armPrefix); _candidate = null;
        _message = $"Switched to {ActivePlane}; direction is free. The plane passes through the last accepted point. " +
            (armPrefix ? "Press N/S/E/W/U/D within 1.2s to lock a direction, or F for free direction." : "");
        _pad.Focus(); Redraw();
    }

    private void DirectionChanged()
    {
        _candidate = null;
        _message = _compass.Direction is { } direction
            ? $"Locked to {CompassRouting.Label(direction)} on {ActivePlane}. Move toward the blue arrow. " +
              "Opposite-side picks are blocked. Repeat Tab then the same letter to release, or Tab then F for free direction."
            : $"Free direction on {ActivePlane}. Ortho and snap apply normally.";
        _pad.Focus(); Redraw();
    }

    private void UndoPoint()
    {
        _compass.CancelPrefix();
        if (_points.Count > 1) _points.RemoveAt(_points.Count - 1);
        _candidate = null; _message = "Last point removed (the source anchor cannot be removed)."; _pad.Focus(); Redraw();
    }

    private void Finish()
    {
        try { Validate(_points); Offsets = _points.ToList(); DialogResult = true; }
        catch (ArgumentException ex) { _message = ex.Message; _pad.Focus(); Redraw(); }
    }

    private void Redraw()
    {
        if (!IsLoaded) return;
        _pad.Children.Clear();
        var (u, v) = PlaneRouting.Axes(ActivePlane); var axes = new[] { "X", "Y", "Z" };
        _heading.Text = $"{ActivePlane} plane · +{axes[u]} right / +{axes[v]} up · " +
            (_compass.Direction is { } locked ? CompassRouting.Label(locked) : "Free direction") + $" · {_points.Count} point(s)";
        _syncingDirection = true;
        _direction.SelectedItem = ((IEnumerable<DirectionChoice>)_direction.ItemsSource).First(choice => choice.Value == _compass.Direction);
        _syncingDirection = false;
        _ortho.IsEnabled = _compass.Direction is null;
        _coordinates.Text = string.Join(Environment.NewLine, _points.Select(p => FormattableString.Invariant($"{p.X:0.###}, {p.Y:0.###}, {p.Z:0.###}")));
        _finish.IsEnabled = _points.Count >= 2;
        _status.Text = _message + (_candidate is { } cursor ? FormattableString.Invariant($"\nCursor XYZ: {cursor.X:0.###}, {cursor.Y:0.###}, {cursor.Z:0.###} mm") : "");
        var w = _pad.ActualWidth; var h = _pad.ActualHeight;
        var interval = Math.Max(25, (double)_snap.SelectedItem * _scale);
        for (var x = w / 2 % interval; x < w; x += interval) DrawLine(new Point(x, 0), new Point(x, h), Brushes.DarkSlateGray, 0.5);
        for (var y = h / 2 % interval; y < h; y += interval) DrawLine(new Point(0, y), new Point(w, y), Brushes.DarkSlateGray, 0.5);
        DrawLine(new Point(w / 2, 0), new Point(w / 2, h), Brushes.SlateGray, 1);
        DrawLine(new Point(0, h / 2), new Point(w, h / 2), Brushes.SlateGray, 1);
        for (var i = 1; i < _points.Count; i++) DrawLine(ToScreen(_points[i - 1]), ToScreen(_points[i]), Brushes.MediumAquamarine, 3);
        foreach (var p in _points)
        {
            var screen = ToScreen(p); var dot = new Ellipse { Width = 8, Height = 8, Fill = Brushes.Aquamarine };
            Canvas.SetLeft(dot, screen.X - 4); Canvas.SetTop(dot, screen.Y - 4); _pad.Children.Add(dot);
        }
        if (_compass.Direction is { } compassDirection)
        {
            var (axis, sign) = CompassRouting.Axis(compassDirection);
            var last = _points[^1];
            var values = new[] { last.X, last.Y, last.Z }; values[axis] += sign * 75 / _scale;
            var start = ToScreen(last); var tip = ToScreen(new RoutePoint(values[0], values[1], values[2]));
            DrawLine(start, tip, Brushes.CornflowerBlue, 4);
            var delta = tip - start; delta.Normalize();
            var normal = new Vector(-delta.Y, delta.X);
            _pad.Children.Add(new Polygon { Fill = Brushes.CornflowerBlue, IsHitTestVisible = false,
                Points = new PointCollection { tip, tip - delta * 12 + normal * 5, tip - delta * 12 - normal * 5 } });
        }
        if (_candidate is { } candidate) DrawLine(ToScreen(_points[^1]), ToScreen(candidate), Brushes.Gold, 2, true);
        var hint = new TextBlock { Text = $"{ActivePlane} · click to focus · Tab + N/S/E/W/U/D locks internal axes", Foreground = Brushes.LightSteelBlue, Background = _pad.Background, Padding = new Thickness(6) };
        Canvas.SetLeft(hint, 8); Canvas.SetTop(hint, 8); _pad.Children.Add(hint);
    }

    private void DrawLine(Point a, Point b, Brush color, double width, bool dashed = false)
    {
        var line = new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = color, StrokeThickness = width, IsHitTestVisible = false };
        if (dashed) line.StrokeDashArray = new DoubleCollection { 4, 3 };
        _pad.Children.Add(line);
    }
}
