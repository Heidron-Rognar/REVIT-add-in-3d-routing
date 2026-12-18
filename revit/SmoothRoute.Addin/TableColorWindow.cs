using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SmoothRoute;

// A small WPF-only RGB picker keeps the table editor independent of WinForms.
internal sealed class TableColorWindow : Window
{
    private readonly TextBox _red;
    private readonly TextBox _green;
    private readonly TextBox _blue;
    private readonly Border _preview;
    private readonly TextBlock _previewText;

    public Color SelectedColor { get; private set; }

    public TableColorWindow(Window owner, Color initial)
    {
        SelectedColor = initial;
        Owner = owner;
        Title = "SmoothRoute — Cell text color";
        Width = 360; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(18) };
        Content = panel;
        panel.Children.Add(new TextBlock
        {
            Text = "Choose the color for the focused cell only.",
            FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12)
        });

        _red = ChannelField("Red (0–255)", initial.R, out var redLabel);
        _green = ChannelField("Green (0–255)", initial.G, out var greenLabel);
        _blue = ChannelField("Blue (0–255)", initial.B, out var blueLabel);
        panel.Children.Add(redLabel); panel.Children.Add(_red);
        panel.Children.Add(greenLabel); panel.Children.Add(_green);
        panel.Children.Add(blueLabel); panel.Children.Add(_blue);

        _previewText = new TextBlock
        {
            Text = "ABC 123", FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(8), Foreground = ContrastingBrush(initial)
        };
        _preview = new Border
        {
            Child = _previewText, Background = new SolidColorBrush(initial),
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Margin = new Thickness(0, 14, 0, 8)
        };
        panel.Children.Add(_preview);

        _red.TextChanged += (_, _) => UpdatePreview();
        _green.TextChanged += (_, _) => UpdatePreview();
        _blue.TextChanged += (_, _) => UpdatePreview();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var ok = new Button
        {
            Content = "Apply color", IsDefault = true,
            Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(4)
        };
        ok.Click += (_, _) =>
        {
            if (!TryReadColor(out var color))
            {
                MessageBox.Show(this, "Enter whole-number red, green, and blue values from 0 to 255.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SelectedColor = color;
            DialogResult = true;
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button
        {
            Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(4)
        });
        panel.Children.Add(buttons);
        UpdatePreview();
    }

    private TextBox ChannelField(string label, byte value, out TextBlock labelBlock)
    {
        labelBlock = new TextBlock
        {
            Text = label, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 5, 0, 3)
        };
        return new TextBox
        {
            Text = value.ToString(), Width = 110, HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(5, 4, 5, 4)
        };
    }

    private void UpdatePreview()
    {
        if (!TryReadColor(out var color)) return;
        _preview.Background = new SolidColorBrush(color);
        _previewText.Foreground = ContrastingBrush(color);
    }

    private bool TryReadColor(out Color color)
    {
        color = Colors.Black;
        if (!TryChannel(_red.Text, out var red) || !TryChannel(_green.Text, out var green) ||
            !TryChannel(_blue.Text, out var blue)) return false;
        color = Color.FromRgb(red, green, blue);
        return true;
    }

    private static bool TryChannel(string text, out byte value)
    {
        value = 0;
        return int.TryParse(text, out var parsed) && parsed >= 0 && parsed <= 255 &&
            (value = (byte)parsed) == parsed;
    }

    private static Brush ContrastingBrush(Color color)
    {
        var luminance = color.R * 0.299 + color.G * 0.587 + color.B * 0.114;
        return luminance > 150 ? Brushes.Black : Brushes.White;
    }
}
