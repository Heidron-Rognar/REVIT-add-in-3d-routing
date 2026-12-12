using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SmoothRoute;

// Plain WPF only. Text is local until the user applies both dimensions together.
internal sealed class ViewportSizeEditor : StackPanel
{
    private readonly TextBlock _title = new() { Foreground = Brushes.LightCyan, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _label = new() { Foreground = Brushes.White };
    private readonly TextBox _first = Field(), _height = Field();
    private readonly StackPanel _heightColumn = new() { Width = 80 };
    private readonly Grid _row = new() { Margin = new Thickness(0, 4, 0, 3) };
    private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private readonly Button _apply = new() { Content = "Apply size", Foreground = Brushes.Black,
        VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(7, 4, 7, 4) };
    private readonly bool _pipe;
    private readonly Action _returnToDrawing;
    private RouteSizeInput _applied;
    private string? _lockReason;
    private string _hint = "";
    public RouteSizeInput Input => new(_first.Text, _applied.Height is null ? null : _height.Text);
    public bool Pending => _lockReason is null && Input != _applied;

    public ViewportSizeEditor(bool pipe, Action<RouteSizeInput> submit, Action returnToDrawing)
    {
        _pipe = pipe; _returnToDrawing = returnToDrawing;
        Margin = new Thickness(0, 0, 0, 10);
        Children.Add(_title); Children.Add(_row); Children.Add(_note);
        _row.ColumnDefinitions.Add(new ColumnDefinition());
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var first = new StackPanel(); first.Children.Add(_label); first.Children.Add(_first);
        _heightColumn.Children.Add(new TextBlock { Text = "Height (mm)", Foreground = Brushes.White }); _heightColumn.Children.Add(_height);
        Grid.SetColumn(_heightColumn, 1); Grid.SetColumn(_apply, 2);
        _row.Children.Add(first); _row.Children.Add(_heightColumn); _row.Children.Add(_apply);
        _first.TextChanged += (_, _) => UpdateNote();
        _height.TextChanged += (_, _) => UpdateNote();
        void Apply()
        {
            if (Pending) submit(Input);
            else _returnToDrawing();
        }
        _apply.Click += (_, _) => Apply();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            if (e.Key == Key.Enter) Apply();
            else { Restore(); _returnToDrawing(); }
        };
    }

    private static TextBox Field() => new() { Foreground = Brushes.Black, Background = Brushes.White,
        MinHeight = 26, Padding = new Thickness(4, 2, 4, 2), Margin = new Thickness(0, 0, 6, 0) };

    // The session refreshes the HUD on pointer motion and idle ticks. Do not put
    // the last applied size back into a field while the user is still typing.
    public void ShowSize(RouteSizeSpec size, string? lockReason, string hint, bool applied)
    {
        var fields = RouteSizeInput.From(size);
        if (!applied && fields == _applied && lockReason == _lockReason && hint == _hint) return;
        var returnFocus = applied && IsKeyboardFocusWithin;
        _applied = fields; _lockReason = lockReason; _hint = hint;
        _title.Text = (_pipe ? "Pipe size" : "Duct size") + " · " + fields.Display + " mm";
        _row.Visibility = lockReason is null ? Visibility.Visible : Visibility.Collapsed;
        _label.Text = size.IsRound ? "Diameter (mm)" : "Width (mm)";
        _heightColumn.Visibility = size.IsRound ? Visibility.Collapsed : Visibility.Visible;
        Restore();
        if (returnFocus) _returnToDrawing();
    }

    private void Restore()
    {
        _first.Text = _applied.First; _height.Text = _applied.Height ?? "";
        UpdateNote();
    }

    private void UpdateNote()
    {
        _apply.IsEnabled = Pending;
        _note.Foreground = Pending ? Brushes.Gold : Brushes.LightSteelBlue;
        _note.Text = Pending ? "Not applied. Enter updates the whole draft. Esc restores the size above." : _lockReason ?? _hint;
    }

    public void Reject(string reason)
    {
        _note.Text = reason + " Size unchanged. Esc resets the fields."; _note.Foreground = Brushes.Salmon;
    }

    public void FocusEdit()
    {
        BringIntoView(); _first.Focus();
    }
}
