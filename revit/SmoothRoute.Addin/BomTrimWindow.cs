using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SmoothRoute;

internal sealed record BomTrimResultRow(long Id, string Category, string Name, string Status, string Reason);

// Modal snapshot-only review. No Revit API calls from UI event handlers.
internal sealed class BomTrimWindow : Window
{
    public BomTrimWindow(string summary, IEnumerable<BomTrimResultRow> rows, bool confirm)
    {
        Title = confirm ? "SmoothRoute — Review Split With Gap · 1 mm · keep both" : "SmoothRoute — Split With Gap results";
        Width = 1100; Height = 700; MinWidth = 800; MinHeight = 500; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(18) }; Content = root;
        var header = new StackPanel(); DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        header.Children.Add(new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        header.Children.Add(new TextBlock
        {
            Text = confirm
                ? "SPLIT WITH GAP: crossing straight native pipes, ducts and conduits ONLY. Keep BOTH outer pieces and remove a 1 mm centerline length centered on the drawn elevation. No outside-side deletion; runs wholly above/below stay untouched. Fittings/accessories and original outer-end connections must stay unchanged. The line represents an infinite plane, including hidden crossing straights across the project. No gap fitting/cap or yellow overrides. Unsafe runs are individually rolled back/skipped. Use a separate BOM copy."
                : "BOTH pieces remain for every successful split. The new inner ends are open and 1 mm apart along the centerline. Original outer endpoints/connections remain. No run wholly above/below was deleted. This does NOT produce a floor-only schedule automatically: delete/filter unwanted sides separately. Each split adds one native instance and removes 1 mm total centerline length. Skipped runs are unchanged. One Undo reverses this invocation.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 12), Foreground = System.Windows.Media.Brushes.Firebrick
        });
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var consent = new CheckBox { Content = "I am working in a separate BOM copy and understand that this splits crossing straights with a 1 mm gap, keeps BOTH sides, and includes hidden crossing runs.",
            Margin = new Thickness(0, 12, 0, 6), Visibility = confirm ? Visibility.Visible : Visibility.Collapsed };
        footer.Children.Add(consent);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; footer.Children.Add(buttons);
        if (confirm)
        {
            var apply = new Button { Content = "Split with 1 mm gap · keep both", IsEnabled = false, Margin = new Thickness(4), Padding = new Thickness(14, 8, 14, 8) };
            consent.Checked += (_, _) => apply.IsEnabled = true; consent.Unchecked += (_, _) => apply.IsEnabled = false;
            apply.Click += (_, _) => DialogResult = true; buttons.Children.Add(apply);
        }
        var close = new Button { Content = confirm ? "Cancel — no changes" : "Close", IsCancel = true, Margin = new Thickness(4), Padding = new Thickness(14, 8, 14, 8) };
        buttons.Children.Add(close);
        footer.Children.Add(new TextBlock { Text = "Select result rows and Ctrl+C to copy IDs, actions and reasons for manual review.", Margin = new Thickness(0, 6, 0, 0) });
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader, CanUserAddRows = false, CanUserDeleteRows = false,
            EnableRowVirtualization = true, ItemsSource = rows.ToArray(), Margin = new Thickness(0, 6, 0, 6) };
        foreach (var (label, property, width) in new[] { ("Element ID", "Id", 95d), ("Category", "Category", 160d), ("Name", "Name", 200d), ("Action / status", "Status", 190d), ("Reason / manual review", "Reason", 520d) })
            grid.Columns.Add(new DataGridTextColumn { Header = label, Binding = new Binding(property), Width = width });
        root.Children.Add(grid);
    }
}
