using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SmoothRoute;

// Modal, viewport-aligned second-point input. The first point is Revit-snapped;
// the endpoint is mapped from the live screen cursor into view-right/view-up.
// No Revit API is called from mouse/key/paint callbacks.
internal sealed class BomTrimLineWindow : Window
{
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Color.FromArgb(2, 0, 0, 0)), ClipToBounds = true, Focusable = true, Cursor = Cursors.Cross };
    private readonly Line _line = new() { Stroke = Brushes.OrangeRed, StrokeThickness = 3, IsHitTestVisible = false };
    private readonly Ellipse _anchor = new() { Width = 10, Height = 10, Fill = Brushes.Cyan, Stroke = Brushes.Black, StrokeThickness = 1, IsHitTestVisible = false };
    private readonly TextBlock _span = new() { Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 0) };
    private readonly ScreenBounds _bounds;
    private readonly ScreenPosition _start;
    private readonly BomTrimScreenMapping _mapping;
    private readonly double _anchorU, _anchorV, _minimum;
    public double EndU { get; private set; }
    public double EndV { get; private set; }
    public double SpanFeet { get; private set; }

    public BomTrimLineWindow(ScreenBounds bounds, ScreenPosition start, BomTrimScreenMapping mapping,
        double anchorU, double anchorV, double minimum)
    {
        _bounds = bounds; _start = start; _mapping = mapping; _anchorU = anchorU; _anchorV = anchorV; _minimum = minimum;
        _ = mapping.ViewPointAt(start.X, start.Y, anchorU, anchorV);
        if (!double.IsFinite(anchorU) || !double.IsFinite(anchorV) || !double.IsFinite(minimum) || minimum <= 0 || !bounds.Contains(start))
            throw new ArgumentException("Invalid cut-line viewport mapping.");
        Title = "SmoothRoute — Draw cut line"; WindowStyle = WindowStyle.None;
        AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        Content = _canvas; _canvas.Children.Add(_line); _canvas.Children.Add(_anchor);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = "FINITE CUT LINE · 1 MM GAP", Foreground = Brushes.LightCyan, FontWeight = FontWeights.Bold });
        text.Children.Add(new TextBlock { Text = "Move in any direction; CLICK to cut every visible straight centerline crossed by the red segment.\nBoth pieces stay with open gap ends. Esc/right-click cancels. Use a project copy.", Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(_span);
        var hud = new Border { Child = text, Background = new SolidColorBrush(Color.FromArgb(235, 22, 36, 51)), Padding = new Thickness(12), IsHitTestVisible = false, MaxWidth = 520 };
        Canvas.SetLeft(hud, 12); Canvas.SetTop(hud, 12); _canvas.Children.Add(hud);
        SourceInitialized += (_, _) => Place();
        Loaded += (_, _) => { Place(); _canvas.Focus(); Draw(_canvas.PointToScreen(Mouse.GetPosition(_canvas))); };
        _canvas.MouseMove += (_, e) => Draw(_canvas.PointToScreen(e.GetPosition(_canvas)));
        _canvas.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; Draw(_canvas.PointToScreen(e.GetPosition(_canvas)));
            if (SpanFeet > _minimum) DialogResult = true;
            else _span.Text = "Line is too short. Move farther, then click.";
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
    private void Draw(Point screen)
    {
        var endpoint = _mapping.ViewPointAt(screen.X, screen.Y, _anchorU, _anchorV);
        EndU = endpoint.X; EndV = endpoint.Y;
        var du = EndU - _anchorU; var dv = EndV - _anchorV;
        SpanFeet = Math.Sqrt(du * du + dv * dv);
        var start = _canvas.PointFromScreen(new Point(_start.X, _start.Y));
        var end = _canvas.PointFromScreen(screen);
        _line.X1 = start.X; _line.Y1 = start.Y; _line.X2 = end.X; _line.Y2 = end.Y;
        Canvas.SetLeft(_anchor, start.X - 5); Canvas.SetTop(_anchor, start.Y - 5);
        _span.Text = $"Line span: {SpanFeet * 304.8:0.###} mm · ΔU {((EndU - _anchorU) * 304.8):0.###}, ΔV {((EndV - _anchorV) * 304.8):0.###} mm";
    }
}
