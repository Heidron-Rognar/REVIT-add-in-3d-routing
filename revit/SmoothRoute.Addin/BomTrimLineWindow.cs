using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SmoothRoute;

// Modal, viewport-aligned SECOND-point input over a camera snapshot. No Revit API
// in mouse/key/paint callbacks and no hooks or synthetic input. Native snaps choose
// the first point; only horizontal line span is chosen here. Owner is disabled, so
// native pan/zoom cannot invalidate the fixed projection while this overlay is open.
internal sealed class BomTrimLineWindow : Window
{
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Color.FromArgb(2, 0, 0, 0)), ClipToBounds = true, Focusable = true, Cursor = Cursors.Cross };
    private readonly Line _line = new() { Stroke = Brushes.OrangeRed, StrokeThickness = 3, IsHitTestVisible = false };
    private readonly Line _plane = new() { Stroke = Brushes.Salmon, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 7, 5 }, IsHitTestVisible = false };
    private readonly Ellipse _anchor = new() { Width = 10, Height = 10, Fill = Brushes.Cyan, Stroke = Brushes.Black, StrokeThickness = 1, IsHitTestVisible = false };
    private readonly TextBlock _span = new() { Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 0) };
    private readonly ScreenBounds _bounds;
    private readonly ScreenPosition _start;
    private readonly BomTrimLineSpan _mapping;
    private readonly double _minimum;
    public double SignedWidth { get; private set; }

    public BomTrimLineWindow(ScreenBounds bounds, ScreenPosition start, double feetPerPixel, double minimum, string elevationSource)
    {
        _bounds = bounds; _start = start; _mapping = new(start.X, feetPerPixel); _minimum = minimum;
        _ = _mapping.WidthAt(start.X);
        if (!double.IsFinite(start.Y) || !bounds.Contains(start) || !double.IsFinite(minimum) || minimum <= 0)
            throw new ArgumentException("Invalid horizontal line preview.");
        Title = "SmoothRoute — Draw horizontal straight-run cut"; WindowStyle = WindowStyle.None;
        AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        Content = _canvas; _canvas.Children.Add(_plane); _canvas.Children.Add(_line); _canvas.Children.Add(_anchor);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = "STRAIGHTS ONLY · HORIZONTAL LOCK", Foreground = Brushes.LightCyan, FontWeight = FontWeights.Bold });
        text.Children.Add(new TextBlock { Text = elevationSource + "\nMove the mouse to extend the red line; click its endpoint.\nHeight stays at the first snap. Esc/right-click cancels.\nZoom/pan before starting; this step only sets the line span.\nDashed guide = infinite straight-run cutting plane, not a fence.", Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(_span);
        var hud = new Border { Child = text, Background = new SolidColorBrush(Color.FromArgb(235, 22, 36, 51)), Padding = new Thickness(12), IsHitTestVisible = false, MaxWidth = 480 };
        Canvas.SetLeft(hud, 12); Canvas.SetTop(hud, 12); _canvas.Children.Add(hud);
        SourceInitialized += (_, _) => Place();
        Loaded += (_, _) => { Place(); _canvas.Focus(); Draw(_canvas.PointToScreen(Mouse.GetPosition(_canvas)).X); };
        _canvas.MouseMove += (_, e) => Draw(_canvas.PointToScreen(e.GetPosition(_canvas)).X);
        _canvas.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; Draw(_canvas.PointToScreen(e.GetPosition(_canvas)).X);
            if (Math.Abs(SignedWidth) > _minimum) DialogResult = true;
            else _span.Text = "Line is too short. Move farther across the view, then click.";
        };
        _canvas.MouseRightButtonDown += (_, e) => { e.Handled = true; DialogResult = false; };
        _canvas.PreviewMouseWheel += (_, e) => e.Handled = true;
        PreviewKeyDown += (_, e) => { e.Handled = true; if (e.Key == Key.Escape) DialogResult = false; };
    }
    private void Place()
    {
        var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var corner = transform.Transform(new Point(_bounds.Left, _bounds.Top));
        var size = transform.Transform(new Vector(_bounds.Right - _bounds.Left, _bounds.Bottom - _bounds.Top));
        Left = corner.X; Top = corner.Y; Width = Math.Max(1, size.X); Height = Math.Max(1, size.Y);
    }
    private void Draw(double screenX)
    {
        SignedWidth = _mapping.WidthAt(screenX);
        var start = _canvas.PointFromScreen(new Point(_start.X, _start.Y));
        var end = _canvas.PointFromScreen(new Point(screenX, _start.Y));
        _line.X1 = start.X; _line.Y1 = _line.Y2 = start.Y; _line.X2 = end.X;
        _plane.X1 = 0; _plane.X2 = _canvas.ActualWidth; _plane.Y1 = _plane.Y2 = start.Y;
        Canvas.SetLeft(_anchor, start.X - 5); Canvas.SetTop(_anchor, start.Y - 5);
        _span.Text = $"Line span: {Math.Abs(SignedWidth) * 304.8:0.###} mm · elevation locked";
    }
}
