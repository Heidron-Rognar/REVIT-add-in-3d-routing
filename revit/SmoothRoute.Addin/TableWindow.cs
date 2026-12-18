using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SmoothRoute;

internal sealed class TableSetupWindow : Window
{
    public int Rows { get; private set; } = TableModel.DefaultRows;
    public int Columns { get; private set; } = TableModel.DefaultColumns;

    public TableSetupWindow(nint owner)
    {
        Title = "SmoothRoute — New table";
        Width = 390; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _ = new WindowInteropHelper(this) { Owner = owner };
        var panel = new StackPanel { Margin = new Thickness(18) };
        Content = panel;
        panel.Children.Add(new TextBlock { Text = "Create a table", FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(new TextBlock { Text = "Choose the initial size. You can add or remove rows and columns after editing.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        var rows = NumberField("Rows", TableModel.DefaultRows.ToString());
        var columns = NumberField("Columns", TableModel.DefaultColumns.ToString());
        panel.Children.Add(rows.Item1); panel.Children.Add(rows.Item2);
        panel.Children.Add(columns.Item1); panel.Children.Add(columns.Item2);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var create = new Button { Content = "Create table", IsDefault = true, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(4) };
        create.Click += (_, _) =>
        {
            if (!int.TryParse(rows.Item2.Text, out var rowCount) || !int.TryParse(columns.Item2.Text, out var columnCount))
            { MessageBox.Show(this, "Enter whole numbers for rows and columns.", Title, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            try
            {
                TableModel.ValidateDimensions(rowCount, columnCount);
                Rows = rowCount; Columns = columnCount; DialogResult = true;
            }
            catch (ArgumentException ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Information); }
        };
        buttons.Children.Add(create);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(4) });
        panel.Children.Add(buttons);
        Loaded += (_, _) => { rows.Item2.Focus(); rows.Item2.SelectAll(); };
    }

    private static (TextBlock Label, TextBox Box) NumberField(string label, string value)
    {
        var text = new TextBlock { Text = label, Margin = new Thickness(0, 4, 0, 3) };
        var box = new TextBox { Text = value, Width = 120, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(5, 4, 5, 4) };
        return (text, box);
    }
}

internal sealed class TableWindow : Window
{
    private readonly TableModel _model;
    private readonly Grid _grid = new() { Background = Brushes.White, ClipToBounds = true };
    private readonly List<List<TextBox>> _editors = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 8, 0, 0) };
    private int _selectedRow;
    private int _selectedColumn;
    private bool _rebuilding;

    public TableModel Table => _model;

    public TableWindow(nint owner, TableModel model, bool isEdit = false)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _model.Validate();
        Title = isEdit ? "SmoothRoute — Revise table" : "SmoothRoute — New table";
        Width = 1100; Height = 720; MinWidth = 720; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _ = new WindowInteropHelper(this) { Owner = owner };

        var root = new DockPanel { Margin = new Thickness(14) }; Content = root;
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        heading.Children.Add(new TextBlock { Text = isEdit ? "Revise saved table" : "Table editor", FontSize = 19, FontWeight = FontWeights.SemiBold });
        heading.Children.Add(new TextBlock { Text = "Type in any cell. Drag the narrow border between columns to make room for text. Alignment buttons apply to the focused cell. After saving, drag the table in Revit; reopen it with Table → Edit existing table.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 0) });
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);

        var structure = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        structure.Children.Add(Button("＋ Add row", AddRow));
        structure.Children.Add(Button("＋ Add column", AddColumn));
        structure.Children.Add(Button("− Remove row", RemoveRow));
        structure.Children.Add(Button("− Remove column", RemoveColumn));
        DockPanel.SetDock(structure, Dock.Top); root.Children.Add(structure);

        var alignment = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        alignment.Children.Add(Label("Horizontal"));
        alignment.Children.Add(Button("Left", () => AlignHorizontal(TableHorizontalAlignment.Left)));
        alignment.Children.Add(Button("Center", () => AlignHorizontal(TableHorizontalAlignment.Center)));
        alignment.Children.Add(Button("Right", () => AlignHorizontal(TableHorizontalAlignment.Right)));
        alignment.Children.Add(Button("Justify", () => AlignHorizontal(TableHorizontalAlignment.Justify)));
        alignment.Children.Add(Label("Vertical"));
        alignment.Children.Add(Button("Top", () => AlignVertical(TableVerticalAlignment.Top)));
        alignment.Children.Add(Button("Center", () => AlignVertical(TableVerticalAlignment.Center)));
        alignment.Children.Add(Button("Bottom", () => AlignVertical(TableVerticalAlignment.Bottom)));
        DockPanel.SetDock(alignment, Dock.Top); root.Children.Add(alignment);

        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var create = Button(isEdit ? "Save revisions" : "Create table", Create); create.IsDefault = true; create.Padding = new Thickness(14, 7, 14, 7);
        actions.Children.Add(create);
        actions.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(6, 0, 0, 0) });
        DockPanel.SetDock(actions, Dock.Right); footer.Children.Add(actions);
        footer.Children.Add(_status); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);

        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, CanContentStretch = false };
        scroll.Content = new Border { Child = _grid, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        root.Children.Add(scroll);
        Closing += (_, _) => ReadColumnWidths();
        Rebuild();
    }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 4, 4, 4) };

    private static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 2, 5, 2) };
        button.Click += (_, _) => click();
        return button;
    }

    private void Rebuild()
    {
        _rebuilding = true;
        try
        {
            _grid.Children.Clear(); _grid.ColumnDefinitions.Clear(); _grid.RowDefinitions.Clear(); _editors.Clear();
            foreach (var width in _model.ColumnWidths)
                _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Pixel), MinWidth = TableModel.MinColumnWidth });
            foreach (var height in _model.RowHeights)
                _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height, GridUnitType.Pixel), MinHeight = TableModel.MinRowHeight });
            _selectedRow = Math.Clamp(_selectedRow, 0, _model.RowCount - 1);
            _selectedColumn = Math.Clamp(_selectedColumn, 0, _model.ColumnCount - 1);
            for (var row = 0; row < _model.RowCount; row++)
            {
                var editorRow = new List<TextBox>(_model.ColumnCount); _editors.Add(editorRow);
                for (var column = 0; column < _model.ColumnCount; column++)
                {
                    var cellRow = row;
                    var cellColumn = column;
                    var cell = _model.Cell(cellRow, cellColumn);
                    var editor = new TextBox
                    {
                        Text = cell.Text, AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.Wrap,
                        TextAlignment = Horizontal(cell.HorizontalAlignment), VerticalContentAlignment = Vertical(cell.VerticalAlignment),
                        Margin = new Thickness(2), Padding = new Thickness(5, 3, 5, 3), BorderThickness = new Thickness(1),
                        BorderBrush = Brushes.LightGray, Background = Brushes.White, Foreground = Brushes.Black,
                        FontFamily = new FontFamily("Segoe UI"), FontSize = 14, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                    };
                    Grid.SetRow(editor, row); Grid.SetColumn(editor, column); Panel.SetZIndex(editor, 1);
                    editor.GotKeyboardFocus += (_, _) => { _selectedRow = cellRow; _selectedColumn = cellColumn; UpdateStatus(); };
                    editor.TextChanged += (_, _) =>
                    {
                        if (_rebuilding) return;
                        if (editor.Text.Length > TableModel.MaxCellTextLength)
                        {
                            _rebuilding = true;
                            try { editor.Text = _model.Cell(cellRow, cellColumn).Text; editor.CaretIndex = editor.Text.Length; }
                            finally { _rebuilding = false; }
                            _status.Text = $"A cell can contain at most {TableModel.MaxCellTextLength} characters.";
                            return;
                        }
                        _model.SetText(cellRow, cellColumn, editor.Text); UpdateStatus();
                    };
                    editorRow.Add(editor); _grid.Children.Add(editor);
                }
            }
            // A splitter spans all rows and sits above the cell editors only at the
            // column boundary, leaving the rest of each TextBox easy to click/edit.
            for (var column = 0; column < _model.ColumnCount - 1; column++)
            {
                var splitter = new GridSplitter
                {
                    Width = 7, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Stretch,
                    ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                    ShowsPreview = true, Cursor = Cursors.SizeWE, ToolTip = "Drag to resize this column and the next one",
                    Background = new SolidColorBrush(Color.FromArgb(45, 100, 120, 140))
                };
                Grid.SetRow(splitter, 0); Grid.SetRowSpan(splitter, _model.RowCount); Grid.SetColumn(splitter, column); Panel.SetZIndex(splitter, 10);
                splitter.DragCompleted += (_, _) => { ReadColumnWidths(); UpdateStatus(); };
                _grid.Children.Add(splitter);
            }
            UpdateStatus();
        }
        finally { _rebuilding = false; }
    }

    private void ReadColumnWidths()
    {
        if (!IsLoaded) return;
        for (var column = 0; column < _grid.ColumnDefinitions.Count; column++)
        {
            var actual = _grid.ColumnDefinitions[column].ActualWidth;
            if (actual > 0) _model.ResizeColumn(column, actual);
        }
    }

    private void SelectCell(int row, int column)
    {
        _selectedRow = Math.Clamp(row, 0, _model.RowCount - 1); _selectedColumn = Math.Clamp(column, 0, _model.ColumnCount - 1);
        _editors[_selectedRow][_selectedColumn].Focus(); UpdateStatus();
    }

    private void AddRow()
    {
        try
        {
            var row = Math.Min(_selectedRow + 1, _model.RowCount); var column = _selectedColumn;
            _model.AddRow(row); Rebuild(); SelectCell(row, column);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private void AddColumn()
    {
        try
        {
            var column = Math.Min(_selectedColumn + 1, _model.ColumnCount); var row = _selectedRow;
            _model.AddColumn(column); Rebuild(); SelectCell(row, column);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private void RemoveRow()
    {
        try
        {
            _model.RemoveRow(_selectedRow); Rebuild(); SelectCell(Math.Min(_selectedRow, _model.RowCount - 1), _selectedColumn);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private void RemoveColumn()
    {
        try
        {
            _model.RemoveColumn(_selectedColumn); Rebuild(); SelectCell(_selectedRow, Math.Min(_selectedColumn, _model.ColumnCount - 1));
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private void AlignHorizontal(TableHorizontalAlignment alignment)
    {
        _model.SetAlignment(_selectedRow, _selectedColumn, alignment, _model.Cell(_selectedRow, _selectedColumn).VerticalAlignment);
        _editors[_selectedRow][_selectedColumn].TextAlignment = Horizontal(alignment); UpdateStatus();
    }

    private void AlignVertical(TableVerticalAlignment alignment)
    {
        _model.SetAlignment(_selectedRow, _selectedColumn, _model.Cell(_selectedRow, _selectedColumn).HorizontalAlignment, alignment);
        _editors[_selectedRow][_selectedColumn].VerticalContentAlignment = Vertical(alignment); UpdateStatus();
    }

    private void Create()
    {
        ReadColumnWidths();
        try { _model.Validate(); DialogResult = true; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void UpdateStatus() => _status.Text = $"{_model.RowCount} rows × {_model.ColumnCount} columns · focused cell {_selectedRow + 1},{_selectedColumn + 1} · Enter adds a line within a cell; Tab moves to the next cell.";

    private static TextAlignment Horizontal(TableHorizontalAlignment alignment) => alignment switch
    {
        TableHorizontalAlignment.Left => TextAlignment.Left,
        TableHorizontalAlignment.Center => TextAlignment.Center,
        TableHorizontalAlignment.Right => TextAlignment.Right,
        TableHorizontalAlignment.Justify => TextAlignment.Justify,
        _ => throw new ArgumentOutOfRangeException(nameof(alignment))
    };

    private static VerticalAlignment Vertical(TableVerticalAlignment alignment) => alignment switch
    {
        TableVerticalAlignment.Top => VerticalAlignment.Top,
        TableVerticalAlignment.Center => VerticalAlignment.Center,
        TableVerticalAlignment.Bottom => VerticalAlignment.Bottom,
        _ => throw new ArgumentOutOfRangeException(nameof(alignment))
    };
}
