using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SmoothRoute;

// UI callbacks read only captured UI/palette values. Revit changes/refreshes happen
// after ShowDialog returns (ribbon) or through the routing ExternalEvent.
internal sealed class AnnotationColorWindow : Window
{
    public AnnotationTextColor SelectedColor { get; private set; }
    public static ComboBox Selector(AnnotationTextColor selected)
    {
        var combo = new ComboBox { SelectedValuePath = "Tag", MinWidth = 230, Foreground = Brushes.Black, Background = Brushes.White };
        foreach (var color in AnnotationColors.All)
        {
            var rgb = AnnotationColors.Resolve(color);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Rectangle { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0), Stroke = Brushes.Gray, StrokeThickness = 1,
                Fill = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B)) });
            row.Children.Add(new TextBlock { Text = AnnotationColors.Label(color), Foreground = Brushes.Black, VerticalAlignment = VerticalAlignment.Center });
            combo.Items.Add(new ComboBoxItem { Tag = color, Content = row, Background = Brushes.White });
        }
        combo.SelectedValue = selected;
        return combo;
    }
    public AnnotationColorWindow(nint owner, AnnotationTextColor selected)
    {
        SelectedColor = selected;
        Title = "SmoothRoute — 3D dimension text color";
        Width = 450; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _ = new WindowInteropHelper(this) { Owner = owner };
        var panel = new StackPanel { Margin = new Thickness(16) }; Content = panel;
        panel.Children.Add(new TextBlock { Text = "Dimension text color", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        var combo = Selector(selected); panel.Children.Add(combo);
        var preview = new TextBlock { Text = "1250 MM", FontSize = 24, Margin = new Thickness(8) };
        var sample = new Border { Child = preview, Margin = new Thickness(0, 12, 0, 8) };
        panel.Children.Add(sample);
        void UpdateSample()
        {
            if (combo.SelectedValue is not AnnotationTextColor color) return;
            var rgb = AnnotationColors.Resolve(color);
            preview.Foreground = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
            sample.Background = color == AnnotationTextColor.Black ? Brushes.White : new SolidColorBrush(Color.FromRgb(35, 42, 52));
        }
        combo.SelectionChanged += (_, _) => UpdateSample(); UpdateSample();
        panel.Children.Add(new TextBlock { Text = "Applies to live and saved SmoothRoute dimension text for this Revit session, across projects. Lines stay solid in their original colors; no leaders. This does not recolor elements or change saved label membership.\n\nA custom color also colors cursor text; its gold line still means not created. Choose Black for light backgrounds or a bright color for dark backgrounds. Default restores pale-blue text and gold cursor text.", TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var apply = new Button { Content = "Apply color", IsDefault = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) };
        apply.Click += (_, _) => { if (combo.SelectedValue is AnnotationTextColor color) { SelectedColor = color; DialogResult = true; } };
        buttons.Children.Add(apply); buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) });
        panel.Children.Add(buttons);
    }
}
