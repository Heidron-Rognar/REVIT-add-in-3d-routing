using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SmoothRoute;

internal enum SystemFamilyAction { None, Highlight, Isolate, ResetIsolation }

internal sealed class SystemChoiceWindow : Window
{
    public long? SystemId { get; private set; }
    public SystemChoiceWindow(IReadOnlyList<SystemFamilyChoice> systems, string seed)
    {
        Title = "SmoothRoute — Choose system"; Width = 680; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(18) }; Content = panel;
        panel.Children.Add(new TextBlock { Text = seed, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = "This element belongs to multiple systems. Choose ONE actual system instance, not every system of that type.",
            Margin = new Thickness(0, 12, 0, 8), TextWrapping = TextWrapping.Wrap });
        var choices = new ComboBox { ItemsSource = systems, DisplayMemberPath = nameof(SystemFamilyChoice.Display), SelectedIndex = 0, MinHeight = 28 };
        panel.Children.Add(choices);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(4) };
        var next = new Button { Content = "Inspect system", IsDefault = true, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(4) };
        next.Click += (_, _) => { if (choices.SelectedItem is SystemFamilyChoice selected) { SystemId = selected.Id; DialogResult = true; } };
        buttons.Children.Add(cancel); buttons.Children.Add(next); panel.Children.Add(buttons);
    }
}

// Pure modal UI over snapshots: even search/check/action callbacks have no Revit API access.
internal sealed class SystemFamilyWindow : Window
{
    private sealed class Row : INotifyPropertyChanged
    {
        public SystemFamilyGroup Group { get; }
        public string Category => Group.Category;
        public string Family => Group.Family;
        public string Type => Group.Type;
        public long TypeId => Group.TypeId;
        public int Count => Group.Count;
        public string Size => Group.Size;
        private bool _checked;
        public bool Checked
        {
            get => _checked;
            set { if (_checked == value) return; _checked = value; PropertyChanged?.Invoke(this, new(nameof(Checked))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public Row(SystemFamilyGroup group) => Group = group;
    }
    private sealed record FamilyChoice(string? Category, string? Family)
    {
        public string Display => Family is null ? "All families in this scope" : $"{Category} · {Family}";
    }
    private readonly ComboBox _family = new() { MinHeight = 28, Margin = new Thickness(0, 4, 0, 8), IsTextSearchEnabled = true };
    private sealed record SizeChoice(string? Size)
    {
        public string Display => Size ?? "All sizes in this family/scope";
    }
    private readonly ComboBox _size = new() { MinHeight = 28, Margin = new Thickness(0, 4, 0, 8), IsTextSearchEnabled = true };
    private bool _updatingSizes;
    private readonly List<Row> _rows;
    private Row[] _filtered = Array.Empty<Row>();
    private readonly DataGrid _grid;
    private readonly TextBox _search = new() { MinHeight = 28, Margin = new Thickness(0, 4, 0, 8) };
    private readonly TextBlock _summary = new() { Margin = new Thickness(0, 8, 0, 8), TextWrapping = TextWrapping.Wrap };
    private readonly Button _highlight, _isolate;
    private bool _batch;
    public SystemFamilyAction Action { get; private set; }
    public IReadOnlyList<SystemFamilyKey> CheckedKeys => _rows.Where(r => r.Checked).Select(r => r.Group.Key).ToArray();

    public SystemFamilyWindow(SystemFamilyChoice system, string seed, SystemFamilySnapshot snapshot, bool canIsolate, bool canReset)
    {
        Title = "SmoothRoute — System Families"; Width = 1150; Height = 780; MinWidth = 850; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _rows = snapshot.Groups.Select(g => new Row(g)).ToList();
        var root = new DockPanel { Margin = new Thickness(18) }; Content = root;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        top.Children.Add(new TextBlock { Text = system.Display, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        top.Children.Add(new TextBlock { Text = seed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) });
        top.Children.Add(new TextBlock { Text = $"{snapshot.Count:N0} typed instances in this scope · {snapshot.Groups.Count:N0} family/type/size rows · {snapshot.Omitted:N0} untyped/uncategorized members omitted. Counts cover the selected scope, not just visible elements.", TextWrapping = TextWrapping.Wrap });
        top.Children.Add(new TextBlock { Text = "Family filter", Margin = new Thickness(0, 10, 0, 0) });
        var families = new[] { new FamilyChoice(null, null) }.Concat(snapshot.Groups
            .Select(g => new FamilyChoice(g.Category, g.Family)).Distinct()
            .OrderBy(f => f.Category, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Family, StringComparer.OrdinalIgnoreCase)).ToArray();
        _family.ItemsSource = families; _family.DisplayMemberPath = nameof(FamilyChoice.Display); _family.SelectedIndex = 0;
        top.Children.Add(_family);
        top.Children.Add(new TextBlock { Text = "Size filter (mm; mixed-port sizes stay combined)" });
        top.Children.Add(_size);
        top.Children.Add(new TextBlock { Text = "Choose Family + Size, then CHECK rows. Check filtered rows selects visible rows. Changing Family or Size clears checks; text search keeps them.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        top.Children.Add(_search);
        var checks = new WrapPanel(); top.Children.Add(checks);
        checks.Children.Add(Button("Check filtered rows", () => SetFiltered(true)));
        checks.Children.Add(Button("Uncheck filtered rows", () => SetFiltered(false)));
        checks.Children.Add(Button("Clear ALL checks", () => { _batch = true; foreach (var row in _rows) row.Checked = false; _batch = false; UpdateSummary(); }));

        var bottom = new StackPanel(); DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        bottom.Children.Add(_summary);
        bottom.Children.Add(new TextBlock { Text = "Highlight uses Revit selection; hidden/cropped elements may not be visible. Isolate uses temporary hide/isolate in the active 3D view and does not override category hiding, phases, design options, view filters or section boxes. No Mark/numbering or permanent graphics overrides.", TextWrapping = TextWrapping.Wrap });
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) }; bottom.Children.Add(actions);
        actions.Children.Add(Button("Reset temporary hide/isolate", () => Complete(SystemFamilyAction.ResetIsolation), canReset));
        _highlight = Button("Highlight checked", () => Complete(SystemFamilyAction.Highlight)); actions.Children.Add(_highlight);
        _isolate = Button("Isolate checked in 3D", () => Complete(SystemFamilyAction.Isolate), canIsolate); actions.Children.Add(_isolate);
        _canIsolate = canIsolate;
        var close = Button("Close", () => { DialogResult = false; }); close.IsCancel = true; actions.Children.Add(close);

        _grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            CanUserReorderColumns = true, EnableRowVirtualization = true, EnableColumnVirtualization = true,
            SelectionMode = DataGridSelectionMode.Extended, Margin = new Thickness(0, 8, 0, 0) };
        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        check.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(Row.Checked)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        _grid.Columns.Add(new DataGridTemplateColumn { Header = "Use", Width = 45, CellTemplate = new DataTemplate { VisualTree = check } });
        Column("Category", nameof(Row.Category), 150); Column("Family", nameof(Row.Family), 220);
        Column("Type", nameof(Row.Type), 200); Column("Size", nameof(Row.Size), 200); Column("Count", nameof(Row.Count), 75); Column("Type ID", nameof(Row.TypeId), 100);
        root.Children.Add(_grid);
        foreach (var row in _rows) row.PropertyChanged += (_, _) => { if (!_batch) UpdateSummary(); };
        _search.TextChanged += (_, _) => ApplyFilter();
        _family.SelectionChanged += (_, _) =>
        {
            // Changing the explicit family filter must not act on hidden checks
            // from a previously chosen family. Text-search changes retain checks.
            ClearChecks(); RefreshSizes(); ApplyFilter();
        };
        _size.SelectionChanged += (_, _) => { if (!_updatingSizes) { ClearChecks(); ApplyFilter(); } };
        RefreshSizes(); ApplyFilter();
    }
    private readonly bool _canIsolate;
    private void Column(string title, string property, double width) => _grid.Columns.Add(new DataGridTextColumn
        { Header = title, Binding = new Binding(property), Width = width, IsReadOnly = true });
    private static Button Button(string text, System.Action click, bool enabled = true)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(3), IsEnabled = enabled };
        button.Click += (_, _) => click(); return button;
    }
    private void ClearChecks()
    {
        _batch = true; foreach (var row in _rows) row.Checked = false; _batch = false;
    }
    private void RefreshSizes()
    {
        var family = (FamilyChoice)_family.SelectedItem;
        var sizes = _rows.Where(r => SystemFamilyInventory.MatchesFamily(r.Group, family.Category, family.Family))
            .Select(r => r.Size).Distinct().OrderBy(s => s, StringComparer.OrdinalIgnoreCase).Select(s => new SizeChoice(s));
        _updatingSizes = true;
        try { _size.ItemsSource = new[] { new SizeChoice(null) }.Concat(sizes).ToArray(); _size.DisplayMemberPath = nameof(SizeChoice.Display); _size.SelectedIndex = 0; }
        finally { _updatingSizes = false; }
    }
    private void ApplyFilter()
    {
        var family = (FamilyChoice)_family.SelectedItem;
        var size = (_size.SelectedItem as SizeChoice)?.Size;
        _filtered = _rows.Where(r => SystemFamilyInventory.MatchesFamily(r.Group, family.Category, family.Family) &&
            (size is null || r.Size == size) &&
            SystemFamilyInventory.Matches(r.Group, _search.Text)).ToArray();
        _grid.ItemsSource = _filtered; UpdateSummary();
    }
    private void SetFiltered(bool value)
    {
        _batch = true; foreach (var row in _filtered) row.Checked = value; _batch = false; UpdateSummary();
    }
    private void UpdateSummary()
    {
        var count = _rows.Where(r => r.Checked).Sum(r => r.Count);
        _summary.Text = $"Search shows {_filtered.Length:N0} rows / {_filtered.Sum(r => r.Count):N0} instances. Checked across ALL rows: {_rows.Count(r => r.Checked):N0} rows / {count:N0} instances.";
        _highlight.IsEnabled = count > 0; _isolate.IsEnabled = _canIsolate && count > 0;
    }
    private void Complete(SystemFamilyAction action)
    {
        if ((action is SystemFamilyAction.Highlight or SystemFamilyAction.Isolate) && CheckedKeys.Count == 0) return;
        Action = action; DialogResult = true;
    }
}
