using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace SmoothRoute;

// Plain WPF value input only. All picking and Revit reads stay in the command.
internal sealed class LengthenPipeWindow : Window
{
    public double DeltaMm { get; private set; }
    private readonly double _currentLengthMm;

    public LengthenPipeWindow(string sourceLabel, double currentLengthMm)
    {
        _currentLengthMm = currentLengthMm;
        Title = "SmoothRoute — Lengthen pipe"; Width = 430; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(18) }; Content = panel;
        panel.Children.Add(new TextBlock
        {
            Text = $"{sourceLabel}\nCurrent length: {currentLengthMm:0.#} mm. This changes that same pipe — no union, elbow, coupling or new segment is inserted.",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock { Text = "Add to the open end (mm) — negative shortens", Margin = new Thickness(0, 12, 0, 4) });
        var length = new TextBox { Text = "500", MinHeight = 26 };
        panel.Children.Add(length);
        var preview = new TextBlock { Text = $"New length: {currentLengthMm + 500:0.#} mm", Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(preview);
        length.TextChanged += (_, _) => preview.Text = double.TryParse(length.Text, NumberStyles.Float,
            CultureInfo.InvariantCulture, out var value)
            ? $"New length: {currentLengthMm + value:0.#} mm"
            : "New length: enter a number";
        panel.Children.Add(new TextBlock
        {
            Text = "The pipe keeps its type, system, size, elevation and slope. Only the picked end moves, along the pipe's own axis; the opposite end and everything connected to it stay exactly as they are. One Undo restores the original length.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 12)
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(4) };
        var apply = new Button { Content = "Lengthen", IsDefault = true, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(4) };
        apply.Click += (_, _) =>
        {
            try
            {
                if (!double.TryParse(length.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                    throw new ArgumentException("Enter the length in mm using a decimal point.");
                DeltaMm = value; DialogResult = true;
            }
            catch (ArgumentException ex) { MessageBox.Show(this, ex.Message, "Check the length", MessageBoxButton.OK, MessageBoxImage.Warning); }
        };
        buttons.Children.Add(cancel); buttons.Children.Add(apply); panel.Children.Add(buttons);
    }
}
