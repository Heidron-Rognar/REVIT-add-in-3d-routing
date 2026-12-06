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
        Title = confirm ? "SmoothRoute — Review Floor BOM Trim" : "SmoothRoute — Floor BOM Trim results";
        Width = 1100; Height = 700; MinWidth = 800; MinHeight = 500; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(18) }; Content = root;
        var header = new StackPanel(); DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        header.Children.Add(new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        header.Children.Add(new TextBlock
        {
            Text = confirm
                ? "DESTRUCTIVE: STRAIGHT NATIVE PIPES, DUCTS AND CONDUITS ONLY, including hidden straights throughout the active project. Fittings, accessories, equipment, trays, curved/flex/fabrication runs and all other objects are excluded from trimming, deletion and recoloring. The line is an INFINITE HORIZONTAL PLANE, not a limited fence. Use a separate BOM copy. Discarded-end connections may become open, but fittings must keep their geometry/type/parameters. Each unsafe straight is rolled back and listed as skipped; other verified straights can complete."
                : "Only successful straight-run trims/deletions changed model quantities. Skipped straights remain unchanged. Fittings/accessories/equipment remain in the model, even outside the floor, so their BOM quantities still need schedule filters or manual review. No yellow overrides are applied or cleared. Removed-straight fitting ports can be open. One Undo reverses the successful straights in this invocation. Review results before saving the BOM copy.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 12), Foreground = System.Windows.Media.Brushes.Firebrick
        });
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var consent = new CheckBox { Content = "I am working in a separate BOM copy and understand that this trims/deletes eligible straights throughout the project, including hidden straights.",
            Margin = new Thickness(0, 12, 0, 6), Visibility = confirm ? Visibility.Visible : Visibility.Collapsed };
        footer.Children.Add(consent);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; footer.Children.Add(buttons);
        if (confirm)
        {
            var apply = new Button { Content = "Apply straight-only cut", IsEnabled = false, Margin = new Thickness(4), Padding = new Thickness(14, 8, 14, 8) };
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
