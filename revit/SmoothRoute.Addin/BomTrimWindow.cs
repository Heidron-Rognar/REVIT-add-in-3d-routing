using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SmoothRoute;

internal sealed record BomTrimResultRow(long Id, string Category, string Name, string Status, string Reason, long? SecondId = null);

// Snapshot-only skipped-run report. No Revit API calls from UI event handlers.
internal sealed class BomTrimWindow : Window
{
    public BomTrimWindow(string summary, IEnumerable<BomTrimResultRow> rows)
    {
        Title = "SmoothRoute — Split With Gap: skipped runs";
        Width = 1100; Height = 700; MinWidth = 800; MinHeight = 500; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var snapshot = rows.ToArray();
        var root = new DockPanel { Margin = new Thickness(18) }; Content = root;
        var header = new StackPanel(); DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        header.Children.Add(new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        header.Children.Add(new TextBlock
        {
            Text = "Only visible centerline crossings inside your drawn segment were targeted. Successful splits keep both pieces with a 1 mm along-run gap. Skipped runs are unchanged. Fittings/accessories are not cut or recolored. One Undo reverses this stroke.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 12), Foreground = System.Windows.Media.Brushes.Firebrick
        });
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; footer.Children.Add(buttons);
        var copy = new Button { Content = "Copy full report", Margin = new Thickness(4), Padding = new Thickness(14, 8, 14, 8) };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(summary + "\r\n\r\n" + string.Join("\r\n\r\n", snapshot.Select(Details)));
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                MessageBox.Show(this, "The clipboard is busy. Try again, or select text in the full-details box and press Ctrl+C.", "Copy full report");
            }
        };
        buttons.Children.Add(copy);
        var close = new Button { Content = "Close", IsCancel = true, Margin = new Thickness(4), Padding = new Thickness(14, 8, 14, 8) };
        buttons.Children.Add(close);
        footer.Children.Add(new TextBlock { Text = "Select result rows and Ctrl+C to copy IDs, actions and reasons for manual review.", Margin = new Thickness(0, 6, 0, 0) });
        var detailsPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        DockPanel.SetDock(detailsPanel, Dock.Bottom); root.Children.Add(detailsPanel);
        detailsPanel.Children.Add(new TextBlock { Text = "Full details for the selected row (select text / Ctrl+C):", Margin = new Thickness(0, 0, 0, 4) });
        var details = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 130, Padding = new Thickness(8) };
        detailsPanel.Children.Add(details);
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader, CanUserAddRows = false, CanUserDeleteRows = false,
            EnableRowVirtualization = true, ItemsSource = snapshot, Margin = new Thickness(0, 6, 0, 6) };
        foreach (var (label, property, width) in new[] { ("Element ID", "Id", 95d), ("Category", "Category", 160d), ("Name", "Name", 200d), ("Action / status", "Status", 190d), ("Reason / manual review", "Reason", 520d) })
            grid.Columns.Add(new DataGridTextColumn { Header = label, Binding = new Binding(property), Width = width });
        grid.SelectionChanged += (_, _) => details.Text = grid.SelectedItem is BomTrimResultRow row ? Details(row) : "";
        root.Children.Add(grid);
        if (snapshot.Length > 0) grid.SelectedIndex = 0;
    }
    private static string Details(BomTrimResultRow row) =>
        $"Element ID: {row.Id} | {row.Category} | {row.Name} | {row.Status}\r\n{row.Reason}";
}
