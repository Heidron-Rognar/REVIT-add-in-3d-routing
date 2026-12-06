using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SmoothRoute;

// Native Revit selection remains available. Enter is scoped to this palette only;
// no key hooks, native-pick Finish interception or simulated keystrokes are used.
internal sealed class LabelSelectionWindow : Window
{
    private readonly Button _apply;
    private readonly TextBlock _count = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.Firebrick };
    private readonly Action<bool> _request;
    private bool _allowClose;

    public LabelSelectionWindow(bool add, Action<bool> request)
    {
        _request = request;
        Title = add ? "SmoothRoute — Apply labels" : "SmoothRoute — Remove labels";
        Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(18) }; Content = panel;
        panel.Children.Add(new TextBlock { Text = "Select elements in Revit, then Enter here", FontSize = 16, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = "Select native straight pipes, ducts or conduits normally in Revit (Ctrl-click to add, Shift-click to remove). Return focus to this panel, then press Enter to apply the CURRENT selection. There is no native Finish step. Enter in Revit's model view is not intercepted.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        panel.Children.Add(_count); panel.Children.Add(_error);
        panel.Children.Add(new TextBlock { Text = "Nothing is saved until Apply/Enter. One Undo reverses the label change. Labels OFF stays OFF; this action does not change visibility.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) });
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; panel.Children.Add(buttons);
        var cancel = new Button { Content = "Cancel · Esc", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) };
        cancel.Click += (_, _) => _request(true);
        _apply = new Button { Content = add ? "Apply labels · Enter" : "Remove labels · Enter", IsDefault = true,
            Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4), IsEnabled = false };
        _apply.Click += (_, _) => _request(false);
        buttons.Children.Add(cancel); buttons.Children.Add(_apply);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            if (!e.IsRepeat && (e.Key == Key.Escape || _apply.IsEnabled)) _request(e.Key == Key.Escape);
        };
        Closing += (_, e) => { if (!_allowClose) { e.Cancel = true; _request(true); } };
    }
    public void UpdateCount(int supported, int skipped, bool enabled, string? note = null)
    {
        _count.Text = note ?? $"Current selection: {supported:N0} supported segment(s), {skipped:N0} unsupported item(s) skipped.";
        _apply.IsEnabled = enabled && supported > 0;
    }
    public void SetError(string? message) => _error.Text = message ?? "";
    public void DisableApply() => _apply.IsEnabled = false;
    public void CloseFromApi() { _allowClose = true; Close(); }
}
