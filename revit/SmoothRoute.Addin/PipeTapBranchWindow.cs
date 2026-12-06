using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace SmoothRoute;

// Plain WPF value input only. All source picking and Revit reads remain in the command.
internal sealed class PipeTapBranchWindow : Window
{
    public double DiameterMm { get; private set; }
    public PipeTapBranchWindow(double mainDiameterMm)
    {
        Title = "SmoothRoute — Pipe tap branch"; Width = 410; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(18) }; Content = panel;
        panel.Children.Add(new TextBlock { Text = $"The main Pipe Type prefers Tap. Main diameter: {mainDiameterMm:0.###} mm. Choose the new branch diameter; type, system and level stay inherited.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = "Branch diameter (mm)", Margin = new Thickness(0, 12, 0, 4) });
        var diameter = new TextBox { Text = mainDiameterMm.ToString("R", CultureInfo.InvariantCulture), MinHeight = 26 };
        panel.Children.Add(diameter);
        panel.Children.Add(new TextBlock { Text = "A smaller or equal branch requires compatible tap family size rules. No reducer or main resize is added. The main remains unsplit. Nothing changes until Create.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 12) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(4) };
        var next = new Button { Content = "Continue", IsDefault = true, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(4) };
        next.Click += (_, _) =>
        {
            try
            {
                if (!double.TryParse(diameter.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                    throw new ArgumentException("Enter the branch diameter in mm using a decimal point.");
                PipeTapGeometry.ValidateBranchSize(mainDiameterMm, value);
                DiameterMm = value; DialogResult = true;
            }
            catch (ArgumentException ex) { MessageBox.Show(this, ex.Message, "Check pipe tap diameter", MessageBoxButton.OK, MessageBoxImage.Warning); }
        };
        buttons.Children.Add(cancel); buttons.Children.Add(next); panel.Children.Add(buttons);
    }
}
