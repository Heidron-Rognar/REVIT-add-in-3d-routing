using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SmoothRoute;

internal enum ViewportOperation { Pick, Cycle, Letter, ClearPrefix, Undo, Review, Draw, ToggleOrtho, Snap, Create, FreeMovement, LockMode, Cancel }
internal sealed record ViewportRequest(ViewportOperation Operation, ScreenPosition? Screen = null, char Letter = '\0',
    bool Reverse = false, double Value = 0, long TimeMs = 0);

// Transparent input surface aligned to the native UIView. All ROUTE/PLANE graphics are rendered
// by DirectContext3D in Revit, not by this window. No native window subclass or global key hook.
internal sealed class ViewportRouteOverlay : Window
{
    // Nonzero alpha is required for reliable per-pixel hit testing of a layered WPF window.
    private readonly Canvas _input = new() { Background = new SolidColorBrush(Color.FromArgb(2, 0, 0, 0)), Focusable = true, Cursor = Cursors.Cross };
    private readonly TextBlock _plane = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, Margin = new Thickness(0, 10, 0, 10) };
    private readonly TextBlock _coordinates = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 11 };
    private readonly Button _create;
    private readonly Button _review;
    private readonly Action<ViewportRequest> _request;
    private bool _drawing = true;
    private bool _allowClose;
    private bool _autoFreeMovement;
    private ScreenBounds _bounds;
    public event Action<ScreenPosition?>? PointerChanged;

    public ViewportRouteOverlay(Action<ViewportRequest> request)
    {
        _request = request;
        Title = "SmoothRoute — 3D viewport routing";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Foreground = Brushes.White;
        var root = new Grid(); Content = root; root.Children.Add(_input);
        var panel = new StackPanel();
        var border = new Border { Background = new SolidColorBrush(Color.FromArgb(246, 22, 36, 51)), BorderBrush = Brushes.SlateGray,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(14),
            Width = 305, MaxHeight = 650, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12),
            Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        root.Children.Add(border);
        panel.Children.Add(new TextBlock { Text = "SMOOTHROUTE · 3D EXTEND", Foreground = Brushes.MediumAquamarine, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(ViewportModeSwitch.Build(false, () => { }, () => Send(new(ViewportOperation.FreeMovement))));
        panel.Children.Add(new TextBlock { Text = "Lock mode captures route clicks. Free movement releases the view for native orbit, pan and zoom.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 11, Margin = new Thickness(0, 2, 0, 10) });
        panel.Children.Add(_plane);
        panel.Children.Add(new TextBlock { Text = "Click in the model area to add a point. Tab changes the plane through the last point. Enter reviews; Esc cancels. Backspace removes a point.", TextWrapping = TextWrapping.Wrap });
        var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) }; panel.Children.Add(controls);
        controls.Children.Add(Button("Cycle plane · Tab", () => Send(new(ViewportOperation.Cycle))));
        controls.Children.Add(Button("Ortho on / off", () => Send(new(ViewportOperation.ToggleOrtho))));
        controls.Children.Add(Button("Undo point", () => Send(new(ViewportOperation.Undo))));
        var snapRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        snapRow.Children.Add(new TextBlock { Text = "Snap (mm)  ", VerticalAlignment = VerticalAlignment.Center });
        var snap = new ComboBox { ItemsSource = new[] { 50d, 100d, 250d, 500d, 1000d }, SelectedIndex = 2, Width = 85, Foreground = Brushes.Black };
        snap.SelectionChanged += (_, _) => _request(new(ViewportOperation.Snap, Value: (double)snap.SelectedItem));
        snapRow.Children.Add(snap); panel.Children.Add(snapRow);
        panel.Children.Add(new TextBlock { Text = "Tab then N/S/E/W/U/D: direction lock. N=+Y, E=+X (internal axes, not Project/True North). Repeat to unlock; Tab then F: free.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 11 });
        var compass = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var letter in "NSEWUDF")
        {
            var selected = letter;
            compass.Children.Add(Button(letter.ToString(), () =>
            {
                var now = Environment.TickCount64;
                _request(new(ViewportOperation.Cycle, TimeMs: now));
                _request(new(ViewportOperation.Letter, Letter: selected, TimeMs: now));
                _input.Focus();
            }));
        }
        panel.Children.Add(compass); panel.Children.Add(_status); panel.Children.Add(_coordinates);
        _review = Button("Review clicked route · Enter", () => Send(new(_drawing ? ViewportOperation.Review : ViewportOperation.Draw)));
        panel.Children.Add(_review);
        _create = Button("Create real pipes…", () => Send(new(ViewportOperation.Create))); panel.Children.Add(_create);
        panel.Children.Add(Button("Cancel entire draft · Esc", () => Send(new(ViewportOperation.Cancel))));
        panel.Children.Add(new TextBlock { Text = "Cyan: accepted draft · Gold: cursor · Red: invalid\nBlue/violet: active plane axes. Wireframes are schematic; no clash or fitting-clearance checking.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 10, Margin = new Thickness(0, 10, 0, 0) });
        _input.MouseMove += (_, e) =>
        {
            var screen = _input.PointToScreen(e.GetPosition(_input)); PointerChanged?.Invoke(new(screen.X, screen.Y));
        };
        _input.MouseLeave += (_, _) => PointerChanged?.Invoke(null);
        _input.MouseLeftButtonDown += (_, e) =>
        {
            _input.Focus();
            if (_drawing)
            {
                var p = _input.PointToScreen(e.GetPosition(_input)); _request(new(ViewportOperation.Pick, new(p.X, p.Y)));
            }
            e.Handled = true;
        };
        _input.LostKeyboardFocus += (_, _) => _request(new(ViewportOperation.ClearPrefix));
        PreviewKeyDown += (_, e) =>
        {
            if (!_input.IsKeyboardFocusWithin || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
            { _request(new(ViewportOperation.ClearPrefix)); return; }
            if (e.Key == Key.Escape) { e.Handled = true; if (!e.IsRepeat) Send(new(ViewportOperation.Cancel)); return; }
            if (!_drawing) return;
            ViewportRequest? action = e.Key switch
            {
                Key.Tab => new(ViewportOperation.Cycle, Reverse: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)),
                Key.Enter => new(ViewportOperation.Review), Key.Back => new(ViewportOperation.Undo), _ => null
            };
            if ((int)e.Key >= (int)Key.A && (int)e.Key <= (int)Key.Z)
                action = new(ViewportOperation.Letter, Letter: (char)('A' + (int)e.Key - (int)Key.A));
            if (action is null) { _request(new(ViewportOperation.ClearPrefix)); return; }
            e.Handled = true; if (!e.IsRepeat) Send(action);
        };
        Deactivated += (_, _) =>
        {
            if (!_autoFreeMovement || _allowClose) return;
            HideForApi(); _request(new(ViewportOperation.FreeMovement));
        };
        Closing += (_, e) => { if (!_allowClose) { e.Cancel = true; _request(new(ViewportOperation.Cancel)); } };
        SourceInitialized += (_, _) => Place(_bounds);
    }

    private static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(2, 3, 2, 3), Foreground = Brushes.Black };
        button.Click += (_, _) => click(); return button;
    }
    private void Send(ViewportRequest request)
    {
        // Release only our WPF capture surface immediately. Revit/API state changes stay queued.
        if (request.Operation == ViewportOperation.FreeMovement) HideForApi();
        _request(request with { TimeMs = request.TimeMs == 0 ? Environment.TickCount64 : request.TimeMs });
        if (request.Operation is not (ViewportOperation.FreeMovement or ViewportOperation.Cancel or ViewportOperation.Create)) _input.Focus();
    }
    public void Place(ScreenBounds bounds)
    {
        _bounds = bounds;
        var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var corner = transform.Transform(new Point(bounds.Left, bounds.Top));
        var size = transform.Transform(new Vector(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top));
        Left = corner.X; Top = corner.Y; Width = Math.Max(1, size.X); Height = Math.Max(1, size.Y);
    }
    public void ShowDrawing(ScreenBounds bounds)
    {
        _autoFreeMovement = false; Place(bounds); Show(); Place(bounds); Activate(); _input.Focus(); _autoFreeMovement = true;
    }
    public void HideForApi() { _autoFreeMovement = false; Hide(); }
    public void UpdateHud(string heading, string status, string coordinates, bool drawing, int pointCount)
    {
        _plane.Text = heading; _status.Text = status; _coordinates.Text = coordinates;
        _drawing = drawing; _input.Cursor = drawing ? Cursors.Cross : Cursors.Arrow;
        _review.Content = drawing ? "Review clicked route · Enter" : "Continue drawing";
        _create.IsEnabled = !drawing && pointCount >= 2;
    }
    public void CloseFromApi() { _allowClose = true; _autoFreeMovement = false; Close(); }
}

// Both surfaces expose the same side-by-side choice. Disabled = currently selected mode.
// This switch controls CAMERA/input capture only, never Ortho, compass locks or route points.
internal static class ViewportModeSwitch
{
    public static Grid Build(bool freeMovement, Action lockMode, Action moveFreely)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition());
        Add("Lock mode", !freeMovement, 0, lockMode, "Capture route clicks and Tab plane shortcuts. Camera navigation is locked.");
        Add("Free movement", freeMovement, 1, moveFreely, "Use native Revit orbit, pan and zoom. Route placement is suspended.");
        return row;

        void Add(string label, bool selected, int column, Action choose, string tooltip)
        {
            var button = new Button { Content = label, IsEnabled = !selected,
                FontWeight = selected ? FontWeights.Bold : FontWeights.Normal,
                Padding = new Thickness(6, 9, 6, 9), Margin = new Thickness(2),
                ToolTip = (selected ? "Current mode. " : "") + tooltip };
            button.Click += (_, _) => choose();
            Grid.SetColumn(button, column); row.Children.Add(button);
        }
    }
}

internal sealed class ViewportFreeMovementWindow : Window
{
    private bool _allowClose;
    public ViewportFreeMovementWindow(Action<ViewportRequest> request)
    {
        Title = "SmoothRoute — Free movement"; Width = 350; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize; WindowStyle = WindowStyle.ToolWindow; ShowInTaskbar = false;
        // Do not take keyboard focus away from Revit when the routing layer deactivates.
        ShowActivated = false;
        var panel = new StackPanel { Margin = new Thickness(14) }; Content = panel;
        panel.Children.Add(ViewportModeSwitch.Build(true, () => request(new(ViewportOperation.LockMode)), () => { }));
        panel.Children.Add(new TextBlock { Text = "FREE MOVEMENT · No route points are placed", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock { Text = "Use Revit's normal navigation in the model area: middle-drag to pan, Shift + middle-drag to orbit, and wheel to zoom (subject to your Revit settings). The accepted draft and working plane stay visible. Choose Lock mode to continue drawing or review.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = "Mode changes keep clicked points, snap, Ortho and direction locks. Changing the active view/document cancels this session. Esc in Revit remains a native Revit shortcut; use Cancel draft here to end routing.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        var cancel = new Button { Content = "Cancel draft", Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(8) };
        cancel.Click += (_, _) => request(new(ViewportOperation.Cancel)); panel.Children.Add(cancel);
        Closing += (_, e) => { if (!_allowClose) { e.Cancel = true; request(new(ViewportOperation.Cancel)); } };
    }
    public void CloseFromApi() { _allowClose = true; Close(); }
}
