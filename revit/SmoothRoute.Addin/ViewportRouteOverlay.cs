using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SmoothRoute;

internal enum ViewportOperation { Pick, NextSuggestion, PreviousSuggestion, SetFittings, SetBends, SetStartMode, SetEndMode, Cycle, CycleDiagonal, SelectPlane, Letter, ClearPrefix, Undo, ToggleOrtho, Toggle45, Snap, FinishFamily, FinishSnap, FinishTakeoff, NearbyEnabled, NearbyTakeoff, UseNearby, NextNearby, LabelsVisible, LiveDimensions, KeepDimensions, LabelTextColor, SetSize, SetSlope, ToggleSlope, ToggleElevationSnap, Create, HoldNavigation, Suspend, ResumeAfterHold, Resume, Cancel }
// Which connection type each side supports, and which one is active. A side with only one
// option gets no combo, so the panel never offers something the geometry cannot do.
internal sealed record ViewportSuggestionModes(bool StartCanEnd, bool StartCanMiddle,
    bool EndCanEnd, bool EndCanMiddle, bool StartIsEnd, bool EndIsEnd,
    IReadOnlyCollection<int>? AvailableElbows = null);

internal sealed record ViewportRequest(ViewportOperation Operation, ScreenPosition? Screen = null, char Letter = '\0',
    bool Reverse = false, double Value = 0, long TimeMs = 0, ViewportPlane Plane = ViewportPlane.XY, AnnotationTextColor TextColor = AnnotationTextColor.Default,
    RouteSizeInput? Size = null);

// Transparent input surface aligned to the native UIView. ROUTE/PLANE graphics are rendered
// by DirectContext3D; only the nearby-target ring/leader is screen-space UI here.
// No native window subclass or global input hook.
internal sealed class ViewportRouteOverlay : Window
{
    // Nonzero alpha is required for reliable per-pixel hit testing of a layered WPF window.
    private readonly Canvas _input = new() { Background = new SolidColorBrush(Color.FromArgb(2, 0, 0, 0)), Focusable = true, Cursor = Cursors.Cross };
    private readonly TextBlock _plane = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, Margin = new Thickness(0, 10, 0, 10) };
    private readonly TextBlock _commitError = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Salmon,
        FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
    private readonly TextBlock _coordinates = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 11 };
    private readonly TextBlock _nearbyStatus = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.PaleGreen, FontSize = 11 };
    private readonly System.Windows.Shapes.Line _guideLine = new() { StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 4, 4 }, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly System.Windows.Shapes.Ellipse _guideRing = new() { Width = 16, Height = 16, StrokeThickness = 2, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Button _useNearby;
    private readonly Button _nextNearby;
    private readonly Button _create;
    private readonly Button _finish;
    private readonly Button _familyFinish;
    private readonly Button _takeoff;
    private readonly ViewportSizeEditor? _sizeEditor;
    private readonly ComboBox _planes;
    private readonly ComboBox? _fittings;
    private readonly List<ComboBoxItem> _fittingItems = new();
    private readonly List<FrameworkElement> _anchorRequiredControls = new();
    private readonly NavigationInputLease _navigation;
    private bool _updatingPlanes;
    private bool _updatingFittings;
    private bool _updatingLabelVisibility;
    private bool _updatingTextColor;
    private readonly ComboBox _labelTextColor;
    private readonly CheckBox _labelsVisible = new() { Content = "Show 3D labels (live + saved)", Foreground = Brushes.LightCyan };
    private readonly PlaneShortcutPrefix _planePrefix = new();
    private readonly Action<ViewportRequest> _request;
    private bool _allowClose;
    private bool _autoSuspend;
    private ScreenBounds _bounds;
    public event Action<ScreenPosition?>? PointerChanged;

    public ViewportRouteOverlay(Action<ViewportRequest> request, IntPtr mainWindow, bool extending, bool isPipe, bool isConduit = false,
        ViewportSuggestionModes? suggestions = null)
    {
        _request = request; _navigation = new NavigationInputLease(mainWindow);
        Title = "SmoothRoute — 3D Routing";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Foreground = Brushes.White;
        var root = new Grid(); Content = root; root.Children.Add(_input);
        _input.ClipToBounds = true; _input.Children.Add(_guideLine); _input.Children.Add(_guideRing);
        var panel = new StackPanel();
        var border = new Border { Background = new SolidColorBrush(Color.FromArgb(246, 22, 36, 51)), BorderBrush = Brushes.SlateGray,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(14),
            Width = 305, MaxHeight = 650, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12),
            Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        root.Children.Add(border);
        panel.Children.Add(new TextBlock { Text = extending ? "3D ROUTING · EXISTING SOURCE" : "3D ROUTING · NEW ROUTE", Foreground = Brushes.MediumAquamarine, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10) });
        // At the top of the scrolling panel, not hidden below the controls/cursor HUD.
        panel.Children.Add(_commitError);
        if (!isConduit)
        {
            _sizeEditor = new ViewportSizeEditor(isPipe, size => _request(new(ViewportOperation.SetSize, Size: size)), () => _input.Focus());
            panel.Children.Add(_sizeEditor);
        }
        panel.Children.Add(new TextBlock { Text = "Hold SPACE + middle-drag → PAN. Hold SPACE + SHIFT + middle-drag → ORBIT. SPACE + wheel → ZOOM. Release Space AND mouse buttons → continue routing.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 12, Margin = new Thickness(0, 2, 0, 10) });
        panel.Children.Add(_plane);
        panel.Children.Add(new TextBlock { Text = "Click to add a point. Tab: XY/XZ/YZ. Tab then Q: 45° lock in this plane. Tab then Space: change to a 45° plane (within 1.2 s). In the model area: Enter commits accepted points, Esc cancels and Backspace undoes a point.", TextWrapping = TextWrapping.Wrap });
        _planes = new ComboBox { ItemsSource = ViewportPlanes.All.Select(plane => new PlaneChoice(plane, ViewportPlanes.Label(plane))).ToArray(),
            DisplayMemberPath = nameof(PlaneChoice.Label), SelectedValuePath = nameof(PlaneChoice.Plane), SelectedValue = ViewportPlane.XY,
            Foreground = Brushes.Black, Margin = new Thickness(0, 4, 0, 6) };
        _planes.SelectionChanged += (_, _) =>
        {
            if (!_updatingPlanes && _planes.SelectedValue is ViewportPlane selected) Send(new(ViewportOperation.SelectPlane, Plane: selected));
        };
        panel.Children.Add(_planes); _anchorRequiredControls.Add(_planes);
        var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) }; panel.Children.Add(controls);
        var mainPlane = Button("Main plane · Tab", () => Send(new(ViewportOperation.Cycle)));
        var diagonalPlane = Button("45° plane · Tab + Space", () => Send(new(ViewportOperation.CycleDiagonal)));
        controls.Children.Add(mainPlane); controls.Children.Add(diagonalPlane);
        _anchorRequiredControls.Add(mainPlane); _anchorRequiredControls.Add(diagonalPlane);
        var inPlane45 = Button("45° in this plane · Tab + Q", () => Send(new(ViewportOperation.Toggle45)));
        controls.Children.Add(inPlane45); _anchorRequiredControls.Add(inPlane45);
        controls.Children.Add(Button("Ortho on / off", () => Send(new(ViewportOperation.ToggleOrtho))));
        controls.Children.Add(Button("Undo point", () => Send(new(ViewportOperation.Undo))));
        _labelsVisible.IsChecked = RouteAnnotationDisplay.Visible;
        _labelsVisible.Checked += (_, _) => { if (!_updatingLabelVisibility) Send(new(ViewportOperation.LabelsVisible, Value: 1)); };
        _labelsVisible.Unchecked += (_, _) => { if (!_updatingLabelVisibility) Send(new(ViewportOperation.LabelsVisible, Value: 0)); };
        panel.Children.Add(_labelsVisible);
        panel.Children.Add(new TextBlock { Text = "Dimension text color (live + saved)", Foreground = Brushes.LightCyan, Margin = new Thickness(0, 6, 0, 2) });
        _labelTextColor = AnnotationColorWindow.Selector(RouteAnnotationDisplay.TextColor);
        _labelTextColor.SelectionChanged += (_, _) =>
        {
            if (!_updatingTextColor && _labelTextColor.SelectedValue is AnnotationTextColor color)
                Send(new(ViewportOperation.LabelTextColor, TextColor: color));
        };
        panel.Children.Add(_labelTextColor);
        panel.Children.Add(new TextBlock { Text = "Text only · session-wide. Custom cursor text uses this color; its gold line still means not created.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 11 });
        var liveDimensions = new CheckBox { Content = "Live 3D dimensions", IsChecked = true, Foreground = Brushes.LightCyan };
        liveDimensions.Checked += (_, _) => Send(new(ViewportOperation.LiveDimensions, Value: 1));
        liveDimensions.Unchecked += (_, _) => Send(new(ViewportOperation.LiveDimensions, Value: 0));
        panel.Children.Add(liveDimensions);
        var keepDimensions = new CheckBox { Content = "Keep labels after Create", IsChecked = false, Foreground = Brushes.LightCyan };
        keepDimensions.Checked += (_, _) => Send(new(ViewportOperation.KeepDimensions, Value: 1));
        keepDimensions.Unchecked += (_, _) => Send(new(ViewportOperation.KeepDimensions, Value: 0));
        panel.Children.Add(keepDimensions);
        panel.Children.Add(new TextBlock { Text = "Length only, in mm · solid nearby line · no leader. Cursor measurements are not created; their line stays gold. Saved labels use actual fitting-trimmed lengths. 3D Labels on the ribbon manages existing segments.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 11 });
        var nearbyOn = new CheckBox { Content = "Nearby connection guides", IsChecked = true, Foreground = Brushes.PaleGreen };
        nearbyOn.Checked += (_, _) => Send(new(ViewportOperation.NearbyEnabled, Value: 1));
        nearbyOn.Unchecked += (_, _) => Send(new(ViewportOperation.NearbyEnabled, Value: 0));
        panel.Children.Add(nearbyOn);
        if (!isPipe && !isConduit)
        {
            var guideTakeoff = new CheckBox { Content = "Guide duct takeoff (not tee)", Foreground = Brushes.White };
            guideTakeoff.Checked += (_, _) => Send(new(ViewportOperation.NearbyTakeoff, Value: 1));
            guideTakeoff.Unchecked += (_, _) => Send(new(ViewportOperation.NearbyTakeoff, Value: 0));
            panel.Children.Add(guideTakeoff);
        }
        panel.Children.Add(_nearbyStatus);
        var nearbyButtons = new WrapPanel();
        _useNearby = Button("Use highlighted snap", () => Send(new(ViewportOperation.UseNearby)));
        _nextNearby = Button("Next target", () => Send(new(ViewportOperation.NextNearby)));
        _useNearby.IsEnabled = _nextNearby.IsEnabled = false;
        nearbyButtons.Children.Add(_useNearby); nearbyButtons.Children.Add(_nextNearby); panel.Children.Add(nearbyButtons);
        _finish = Button(isPipe ? "Snap finish · pipe end / Tee–Tap" : "Snap finish to existing · end / tee", () => Send(new(ViewportOperation.FinishSnap)));
        _familyFinish = Button("Snap finish · FAMILY CONNECTOR", () => Send(new(ViewportOperation.FinishFamily)));
        panel.Children.Add(_familyFinish);
        _takeoff = Button("Snap finish · duct takeoff (no split)", () => Send(new(ViewportOperation.FinishTakeoff)));
        panel.Children.Add(_finish);
        if (!isPipe && !isConduit) panel.Children.Add(_takeoff);
        if (suggestions is not null)
        {
            var suggestionRow = new WrapPanel();
            suggestionRow.Children.Add(Button("◀ Previous suggestion", () => Send(new(ViewportOperation.PreviousSuggestion))));
            suggestionRow.Children.Add(Button("Next suggestion ▶", () => Send(new(ViewportOperation.NextSuggestion))));
            panel.Children.Add(suggestionRow);
            panel.Children.Add(new TextBlock { Text = "Fittings the auto route must use", Foreground = Brushes.LightCyan,
                Margin = new Thickness(0, 8, 0, 2) });
            var fittings = new ComboBox { Width = 200, Foreground = Brushes.Black, Margin = new Thickness(0, 0, 0, 4) };
            _fittings = fittings;
            var anyItem = new ComboBoxItem { Content = "Any number", Tag = -1, Foreground = Brushes.Black };
            fittings.Items.Add(anyItem);
            _fittingItems.Add(anyItem);
            for (var count = 0; count <= 8; count++)
            {
                var item = new ComboBoxItem
                {
                    Content = count == 0 ? "0 · straight" : $"{count}",
                    Tag = count,
                    Foreground = Brushes.Black
                };
                fittings.Items.Add(item);
                _fittingItems.Add(item);
            }
            fittings.SelectedIndex = 0;
            UpdateSuggestionFittings(suggestions.AvailableElbows ?? Array.Empty<int>(), null);
            fittings.SelectionChanged += (_, _) =>
            {
                if (_updatingFittings || fittings.SelectedItem is not ComboBoxItem { Tag: int value, IsEnabled: true }) return;
                Send(new(ViewportOperation.SetFittings, Value: value));
            };
            panel.Children.Add(fittings);
            panel.Children.Add(new TextBlock { Text = "Bends the auto route may use", Foreground = Brushes.LightCyan,
                Margin = new Thickness(0, 8, 0, 2) });
            var bends = new ComboBox { Width = 200, Foreground = Brushes.Black, Margin = new Thickness(0, 0, 0, 4) };
            bends.ItemsSource = new[] { "45° and 90°", "45° only", "90° only" };
            bends.SelectedIndex = 0;
            bends.SelectionChanged += (_, _) =>
            {
                if (bends.SelectedIndex < 0) return;
                Send(new(ViewportOperation.SetBends, Value: bends.SelectedIndex));
            };
            panel.Children.Add(bends);
            if (suggestions.StartCanEnd && suggestions.StartCanMiddle)
            {
                panel.Children.Add(new TextBlock { Text = "First run: connect at", Foreground = Brushes.LightCyan,
                    Margin = new Thickness(0, 8, 0, 2) });
                var startMode = new ComboBox { Foreground = Brushes.Black, Width = 200, Margin = new Thickness(0, 0, 0, 4) };
                startMode.ItemsSource = new[] { "End", "Middle" };
                startMode.SelectedIndex = suggestions.StartIsEnd ? 0 : 1;
                startMode.SelectionChanged += (_, _) =>
                {
                    if (startMode.SelectedIndex < 0) return;
                    Send(new(ViewportOperation.SetStartMode, Value: startMode.SelectedIndex == 0 ? 1 : 0));
                };
                panel.Children.Add(startMode);
            }
            if (suggestions.EndCanEnd && suggestions.EndCanMiddle)
            {
                panel.Children.Add(new TextBlock { Text = "Second run: connect at", Foreground = Brushes.LightCyan,
                    Margin = new Thickness(0, 8, 0, 2) });
                var endMode = new ComboBox { Foreground = Brushes.Black, Width = 200, Margin = new Thickness(0, 0, 0, 4) };
                endMode.ItemsSource = new[] { "End", "Middle" };
                endMode.SelectedIndex = suggestions.EndIsEnd ? 0 : 1;
                endMode.SelectionChanged += (_, _) =>
                {
                    if (endMode.SelectedIndex < 0) return;
                    Send(new(ViewportOperation.SetEndMode, Value: endMode.SelectedIndex == 0 ? 1 : 0));
                };
                panel.Children.Add(endMode);
            }
            panel.Children.Add(new TextBlock { Text = "Elbow counts that cannot be built for the active connection and bend settings are greyed out until changing the connection or bend rule makes them possible. Picking an enabled count strictly filters to routes using that exact number of elbows. 45° only strictly requires every bend to be 45° (90° elbows excluded); 90° only strictly requires every bend to be 90° (45° elbows and wyes excluded). If the active settings cannot be satisfied, the proposal is cleared instead of falling back.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 11 });
        }
        panel.Children.Add(new TextBlock { Text = (isPipe ? "Pipe branches use the main type’s Tee/Tap preference; the first segment may leave at 45° (wye/lateral, needs matching content) or 90°. " : "Duct/conduit branches stay 90°. ") + "Pick a run or use FAMILY CONNECTOR for an exact free equipment/fitting port. Family finishes require a straight outward approach. Finish snap overrides grid/plane; inspect the final segment. Backspace removes the finish connection. Nothing connects until Create.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 11 });
        var snapRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        snapRow.Children.Add(new TextBlock { Text = "Snap (mm)  ", VerticalAlignment = VerticalAlignment.Center });
        var snap = new ComboBox { ItemsSource = new[] { 50d, 100d, 250d, 500d, 1000d }, SelectedIndex = 2, Width = 85, Foreground = Brushes.Black };
        snap.SelectionChanged += (_, _) => _request(new(ViewportOperation.Snap, Value: (double)snap.SelectedItem));
        snapRow.Children.Add(snap); panel.Children.Add(snapRow);

        var elevSnap = new CheckBox { Content = "Snap elevation to levels / points", IsChecked = true, Foreground = Brushes.LightCyan, Margin = new Thickness(0, 4, 0, 2) };
        elevSnap.Checked += (_, _) => Send(new(ViewportOperation.ToggleElevationSnap, Value: 1));
        elevSnap.Unchecked += (_, _) => Send(new(ViewportOperation.ToggleElevationSnap, Value: 0));
        panel.Children.Add(elevSnap);

        var slopeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6) };
        var slopeOn = new CheckBox { Content = "Slope %", IsChecked = false, Foreground = Brushes.LightCyan, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var slopeBox = new TextBox { Text = "0", Width = 60, Foreground = Brushes.Black, Background = Brushes.White, Margin = new Thickness(0, 0, 6, 0) };
        void SendSlope() { if (double.TryParse(slopeBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) Send(new(ViewportOperation.SetSlope, Value: v)); }
        slopeBox.LostFocus += (_, _) => SendSlope();
        slopeBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; SendSlope(); _input.Focus(); } };
        slopeOn.Checked += (_, _) => { Send(new(ViewportOperation.ToggleSlope, Value: 1)); SendSlope(); };
        slopeOn.Unchecked += (_, _) => Send(new(ViewportOperation.ToggleSlope, Value: 0));
        slopeRow.Children.Add(slopeOn); slopeRow.Children.Add(slopeBox);
        slopeRow.Children.Add(new TextBlock { Text = "(+up / -down)", VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.LightSteelBlue, FontSize = 11 });
        panel.Children.Add(slopeRow);
        panel.Children.Add(new TextBlock { Text = "Slope applies to horizontal segments from the last point. Elevation snap picks nearest level/source/draft Z within tolerance.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 10, Margin = new Thickness(0, 0, 0, 6) });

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
        panel.Children.Add(compass); _anchorRequiredControls.Add(compass); panel.Children.Add(_status); panel.Children.Add(_coordinates);
        panel.Children.Add(new TextBlock { Text = "Create commits only accepted points, excluding the gold cursor segment. No extra review/confirmation. No clash checking. Undo once after creation to remove the route.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, Margin = new Thickness(0, 8, 0, 4), FontSize = 11 });
        _create = Button(isConduit ? "Create real conduits · Enter" : isPipe ? "Create real pipes · Enter" : "Create real ducts · Enter", () => Send(new(ViewportOperation.Create))); panel.Children.Add(_create);
        panel.Children.Add(Button("Cancel entire draft · Esc", () => Send(new(ViewportOperation.Cancel))));
        panel.Children.Add(new TextBlock { Text = "Cyan: accepted draft · Gold: cursor · Coral-red: tight/warning (clickable) · Red: blocked/failed\nDashed green: nearby · Amber: blocked (not connected)\nBlue/violet: active plane axes. Wireframes are schematic; no clash checking.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, FontSize = 10, Margin = new Thickness(0, 10, 0, 0) });
        _input.MouseMove += (_, e) =>
        {
            var screen = _input.PointToScreen(e.GetPosition(_input)); PointerChanged?.Invoke(new(screen.X, screen.Y));
        };
        _input.MouseLeave += (_, _) => PointerChanged?.Invoke(null);
        _input.MouseLeftButtonDown += (_, e) =>
        {
            _planePrefix.Cancel(); _input.Focus();
            var p = _input.PointToScreen(e.GetPosition(_input)); Send(new(ViewportOperation.Pick, new(p.X, p.Y)));
            e.Handled = true;
        };
        _input.LostKeyboardFocus += (_, _) => ClearPrefixes();
        PreviewKeyDown += (_, e) =>
        {
            if (!_input.IsKeyboardFocusWithin || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
            { ClearPrefixes(); return; }
            if (e.Key == Key.Escape) { e.Handled = true; if (!e.IsRepeat) Send(new(ViewportOperation.Cancel)); return; }
            if (e.Key == Key.Space)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                {
                    if (_planePrefix.TrySpace(Environment.TickCount64, out var reverse,
                        Keyboard.IsKeyDown(Key.Tab), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)))
                    { Send(new(ViewportOperation.CycleDiagonal, Reverse: reverse)); return; }
                    try
                    {
                        _navigation.Begin(); HideForApi(); _request(new(ViewportOperation.HoldNavigation));
                    }
                    catch (Exception ex) { _navigation.Stop(); _status.Text = ex.Message; }
                }
                return;
            }
            ViewportRequest? action = e.Key switch
            {
                Key.Tab => new(ViewportOperation.Cycle, Reverse: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)),
                Key.Enter => new(ViewportOperation.Create), Key.Back => new(ViewportOperation.Undo), _ => null
            };
            if ((int)e.Key >= (int)Key.A && (int)e.Key <= (int)Key.Z)
                action = new(ViewportOperation.Letter, Letter: (char)('A' + (int)e.Key - (int)Key.A));
            if (action is null) { ClearPrefixes(); return; }
            e.Handled = true;
            if (!e.IsRepeat)
            {
                var now = Environment.TickCount64;
                if (e.Key == Key.Tab) _planePrefix.Arm(now, action.Reverse);
                Send(action with { TimeMs = now });
            }
        };
        Deactivated += (_, _) =>
        {
            if (!_autoSuspend || _allowClose) return;
            StopNavigation(); HideForApi(); _request(new(ViewportOperation.Suspend));
        };
        Closing += (_, e) => { if (!_allowClose) { e.Cancel = true; _request(new(ViewportOperation.Cancel)); } };
        SourceInitialized += (_, _) => Place(_bounds);
    }

    private static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(2, 3, 2, 3), Foreground = Brushes.Black };
        button.Click += (_, _) => click(); return button;
    }
    private void ClearPrefixes()
    {
        _planePrefix.Cancel(); _request(new(ViewportOperation.ClearPrefix));
    }
    private void Send(ViewportRequest request)
    {
        if (request.Operation != ViewportOperation.Cycle) _planePrefix.Cancel();
        // Never commit or lock a finish against an old size while an edit is pending.
        if (_sizeEditor?.Pending == true && request.Operation is (ViewportOperation.Pick or ViewportOperation.Create or ViewportOperation.FinishSnap or
            ViewportOperation.FinishFamily or ViewportOperation.FinishTakeoff or ViewportOperation.UseNearby))
        {
            _sizeEditor.FocusEdit();
            return;
        }
        // Release only our WPF capture surface immediately. Revit/API state changes stay queued.
        _request(request with { TimeMs = request.TimeMs == 0 ? Environment.TickCount64 : request.TimeMs });
        if (request.Operation is not (ViewportOperation.Cancel or ViewportOperation.Create)) _input.Focus();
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
        _autoSuspend = false; Place(bounds); Show(); Place(bounds); Activate(); _input.Focus(); _autoSuspend = true;
    }
    public void HideForApi() { _planePrefix.Cancel(); _autoSuspend = false; Hide(); }
    // Called by the existing UI timer. Win32 input state only: no Revit document/view access.
    public void PollNavigation()
    {
        if (!_navigation.IsHolding) return;
        var action = _navigation.Poll();
        if (action == HoldNavigationAction.ResumeRouting) _request(new(ViewportOperation.ResumeAfterHold));
        else if (action == HoldNavigationAction.Suspend) _request(new(ViewportOperation.Suspend));
    }
    public void StopNavigation() => _navigation.Stop();
    public bool CanResumeNavigation => _navigation.CanResume;
    public void ShowSize(RouteSizeSpec size, string? lockReason, string hint, bool applied = false) =>
        _sizeEditor?.ShowSize(size, lockReason, hint, applied);
    // An ExternalEvent may arrive after Esc or another keystroke. Don't let an
    // old submitted value overwrite newer input or a reverted edit.
    public bool IsCurrentSizeEdit(RouteSizeInput input) => _sizeEditor?.Input == input;
    public void RejectSize(string reason) => _sizeEditor?.Reject(reason);
    public void SetLabelVisibility(bool visible)
    {
        _updatingLabelVisibility = true;
        try { _labelsVisible.IsChecked = visible; }
        finally { _updatingLabelVisibility = false; }
    }
    public void SetLabelTextColor(AnnotationTextColor color)
    {
        _updatingTextColor = true;
        try { _labelTextColor.SelectedValue = color; }
        finally { _updatingTextColor = false; }
    }
    public void UpdateSuggestionFittings(IReadOnlyCollection<int> availableElbows, int? selectedElbows)
    {
        if (_fittings is null || _fittingItems.Count == 0) return;
        _updatingFittings = true;
        try
        {
            var available = availableElbows.ToHashSet();
            _fittingItems[0].IsEnabled = true;
            _fittingItems[0].Foreground = Brushes.Black;
            for (var count = 0; count <= 8; count++)
            {
                var item = _fittingItems[count + 1];
                var possible = available.Contains(count);
                var baseLabel = count == 0 ? "0 · straight" : $"{count}";
                item.IsEnabled = possible;
                item.Content = possible ? baseLabel : $"{baseLabel} (unavailable)";
                item.Foreground = possible ? Brushes.Black : Brushes.Gray;
            }
            var targetIndex = selectedElbows is { } target and >= 0 and <= 8 ? target + 1 : 0;
            if (_fittings.SelectedIndex != targetIndex)
                _fittings.SelectedIndex = targetIndex;
            _fittings.IsEnabled = available.Count > 0 || selectedElbows is not null;
        }
        finally { _updatingFittings = false; }
    }
    public void UpdateHud(string heading, string status, string coordinates, ViewportPlane plane, int pointCount,
        bool finished = false, string? commitError = null, RoutePreviewSeverity severity = RoutePreviewSeverity.Ok)
    {
        _plane.Text = heading; _status.Text = status; _coordinates.Text = coordinates;
        _status.Foreground = severity switch
        {
            RoutePreviewSeverity.HardBlock => Brushes.Salmon,
            RoutePreviewSeverity.SoftWarning => Brushes.LightSalmon,
            _ => Brushes.LightSteelBlue
        };
        _commitError.Text = commitError ?? "";
        _commitError.Visibility = commitError is null ? Visibility.Collapsed : Visibility.Visible;
        _updatingPlanes = true;
        try { _planes.SelectedValue = plane; } finally { _updatingPlanes = false; }
        _create.IsEnabled = pointCount >= 2;
        _familyFinish.IsEnabled = _finish.IsEnabled = _takeoff.IsEnabled = pointCount > 0 && !finished;
        foreach (var control in _anchorRequiredControls) control.IsEnabled = pointCount > 0;
    }
    public void UpdateNearby(string status, bool canUse, bool canCycle, ScreenPosition? from, ScreenPosition? target)
    {
        _nearbyStatus.Text = status;
        _nearbyStatus.Foreground = canUse ? Brushes.PaleGreen : Brushes.Orange;
        _useNearby.IsEnabled = canUse; _nextNearby.IsEnabled = canCycle;
        if (from is not { } a || target is not { } b)
        { _guideLine.Visibility = _guideRing.Visibility = Visibility.Collapsed; return; }
        var start = _input.PointFromScreen(new Point(a.X, a.Y));
        var end = _input.PointFromScreen(new Point(b.X, b.Y));
        _guideLine.X1 = start.X; _guideLine.Y1 = start.Y; _guideLine.X2 = end.X; _guideLine.Y2 = end.Y;
        _guideLine.Stroke = _guideRing.Stroke = canUse ? Brushes.PaleGreen : Brushes.Orange;
        Canvas.SetLeft(_guideRing, end.X - 8); Canvas.SetTop(_guideRing, end.Y - 8);
        _guideLine.Visibility = _guideRing.Visibility = Visibility.Visible;
    }
    public void CloseFromApi() { _allowClose = true; _autoSuspend = false; _navigation.Dispose(); Close(); }
    private sealed record PlaneChoice(ViewportPlane Plane, string Label);
}

// Only shown if automatic return is unsafe (e.g. Alt+Tab, modal dialog, minimized view).
internal sealed class ViewportRecoveryWindow : Window
{
    private bool _allowClose;
    public ViewportRecoveryWindow(Action<ViewportRequest> request)
    {
        Title = "SmoothRoute — routing suspended"; Width = 350; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize; WindowStyle = WindowStyle.ToolWindow; ShowInTaskbar = false; ShowActivated = false;
        var panel = new StackPanel { Margin = new Thickness(14) }; Content = panel;
        panel.Children.Add(new TextBlock { Text = "The routing capture was released. The clicked draft stays visible. Finish any Revit command or dialog, then resume. Switching view/document cancels the draft.", TextWrapping = TextWrapping.Wrap });
        foreach (var pair in new[] { ("Resume routing", ViewportOperation.Resume), ("Cancel draft", ViewportOperation.Cancel) })
        {
            var operation = pair.Item2;
            var button = new Button { Content = pair.Item1, Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(8) };
            button.Click += (_, _) => request(new(operation)); panel.Children.Add(button);
        }
        Closing += (_, e) => { if (!_allowClose) { e.Cancel = true; request(new(ViewportOperation.Cancel)); } };
    }
    public void CloseFromApi() { _allowClose = true; Close(); }
}
