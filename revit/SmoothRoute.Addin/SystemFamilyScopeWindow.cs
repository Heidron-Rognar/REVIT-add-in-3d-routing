using System.Windows;
using System.Windows.Controls;

namespace SmoothRoute;

// Only value snapshots. Choosing a scope does not pick/read elements from WPF callbacks.
internal sealed class SystemFamilyScopeWindow : Window
{
    public bool ConnectedSystem { get; private set; }
    public SystemFamilyChoice? SystemType { get; private set; }
    public SystemFamilyScopeWindow(IReadOnlyList<SystemFamilyChoice> types)
    {
        Title = "SmoothRoute — Family + System Type + Size filter";
        Width = 760; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(18) }; Content = panel;
        panel.Children.Add(new TextBlock { Text = "Filter families by System Type", FontSize = 18, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = "Choose a native Piping or HVAC System Type. The filter searches the project across separate connected systems and disconnected elements with that built-in type assignment. Then choose a family and check its type rows to count, highlight or isolate.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) });
        var choices = new ComboBox { ItemsSource = types, DisplayMemberPath = nameof(SystemFamilyChoice.Display),
            SelectedIndex = types.Count > 0 ? 0 : -1, MinHeight = 28, IsTextSearchEnabled = true };
        panel.Children.Add(choices);
        if (types.Count == 0) panel.Children.Add(new TextBlock { Text = "No native piping/HVAC System Types were found. You can still try the connected-system picker.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = "System Type is not System Name or System Classification. Matching uses native type IDs, not custom text parameters. Linked models and electrical/conduit systems are outside this filter.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 12) });
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; panel.Children.Add(buttons);
        var connected = new Button { Content = "Connected system only (pick)", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) };
        connected.Click += (_, _) => { ConnectedSystem = true; DialogResult = true; };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) };
        var next = new Button { Content = "Filter by System Type", IsDefault = true, IsEnabled = types.Count > 0,
            Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) };
        next.Click += (_, _) => { if (choices.SelectedItem is SystemFamilyChoice selected) { SystemType = selected; DialogResult = true; } };
        buttons.Children.Add(connected); buttons.Children.Add(cancel); buttons.Children.Add(next);
    }
}
