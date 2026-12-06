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
                ? "DESTRUCTIVE: MEP CATEGORIES ONLY across the active project, including hidden MEP, all views and phases. Architecture and structure are excluded from edits AND yellow review. The drawn line represents an INFINITE HORIZONTAL PLANE, not a fence limited to its length. Use only a separate saved BOM copy. Native schedules change; some quantities/family geometry cannot be split. Review rows are left intact and colored yellow in this view where possible. Dependency/editability checks at Apply may move more rows to review. If only yellow graphics cannot be verified, verified model cuts can be kept while review rows are reported UNMARKED."
                : "Yellow means manual BOM review is still required—not a completed trim. Overrides are per-element in the active view only; hidden elements may stay invisible. Unmarked rows could not receive a yellow override. Grids, levels, bubbles and annotations are never intentionally deleted. One Undo reverses the complete operation, including yellow overrides. Review before saving this BOM copy.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 12), Foreground = System.Windows.Media.Brushes.Firebrick
        });
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var consent = new CheckBox { Content = "I am working in a separate BOM copy and understand that this modifies MEP throughout the active project (including hidden MEP).",
            Margin = new Thickness(0, 12, 0, 6), Visibility = confirm ? Visibility.Visible : Visibility.Collapsed };
        footer.Children.Add(consent);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; footer.Children.Add(buttons);
        if (confirm)
        {
            var apply = new Button { Content = "Apply cut + yellow review", IsEnabled = false, Margin = new Thickness(4), Padding = new Thickness(14, 8, 14, 8) };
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
