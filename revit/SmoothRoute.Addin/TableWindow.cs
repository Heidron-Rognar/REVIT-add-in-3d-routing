using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    private readonly ComboBox _fontFamily = new()
    {
        IsEditable = true, MinWidth = 170, MaxWidth = 250, VerticalContentAlignment = VerticalAlignment.Center,
        Background = Brushes.White, Foreground = Brushes.Black
    };
    private readonly CheckBox _bold = new() { Content = "Bold", VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox _italic = new() { Content = "Italic", VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _colorButton = new()
    {
        Content = "Text color", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 2, 5, 2)
    };
    private readonly TextBlock _styleStatus = new() { Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 4, 4, 4) };
    private readonly Slider _scaleSlider = new() { Minimum = 50, Maximum = 200, Width = 170, TickFrequency = 10, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _scaleStatus = new() { MinWidth = 48, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 2, 6, 2) };
    private const double RowHeaderWidth = 42;
    private const double ColumnHeaderHeight = 28;
    private const double ResizeHandleSize = 7;
    private Point _headerDragStart;
    private int _headerDragIndex = -1;
    private bool _headerDragIsRow;
    private bool _headerDragArmed;
    private bool _headerDragStarted;
    private int _selectedRow;
    private int _selectedColumn;
    private int _selectedColor = TableTextStyle.DefaultColor;
    private bool _rebuilding;
    private bool _updatingStyleControls;
    private bool _fontDirty;
    private bool _rangeSelecting;
    private bool _hasRangeSelection;
    private int _rangeAnchorRow;
    private int _rangeAnchorColumn;
    private int _rangeFocusRow;
    private int _rangeFocusColumn;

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
        heading.Children.Add(new TextBlock { Text = "Type in any cell. Ctrl+drag selects cells; drag header bodies to reorder rows or columns, and drag header edges to resize adjacent rows or columns. Resizing keeps the font size and allows text to wrap or overflow. Scale the whole table below. After saving, drag it in Revit; reopen it with Table → Edit existing table.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 0) });
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);

        var structure = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        structure.Children.Add(Button("＋ Add row", AddRow));
        structure.Children.Add(Button("＋ Add column", AddColumn));
        structure.Children.Add(Button("− Remove row", RemoveRow));
        structure.Children.Add(Button("− Remove column", RemoveColumn));
        DockPanel.SetDock(structure, Dock.Top); root.Children.Add(structure);

        var sizing = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        sizing.Children.Add(Label("Whole table scale"));
        _scaleSlider.Value = _model.ScaleFactor * 100;
        sizing.Children.Add(_scaleSlider);
        _scaleStatus.Text = $"{_model.ScaleFactor:P0}";
        sizing.Children.Add(_scaleStatus);
        _scaleSlider.ValueChanged += (_, _) =>
        {
            if (_rebuilding) return;
            try
            {
                ReadColumnWidths(); ReadRowHeights();
                _model.ScaleFactor = _scaleSlider.Value / 100.0;
                _scaleStatus.Text = $"{_model.ScaleFactor:P0}";
                Rebuild();
            }
            catch (Exception ex) { _status.Text = "Scale was not applied: " + ex.Message; }
        };
        DockPanel.SetDock(sizing, Dock.Top); root.Children.Add(sizing);

        var selectionTools = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        selectionTools.Children.Add(Button("Select all table", SelectEntireTable));
        selectionTools.Children.Add(Button("Select row", SelectRow));
        selectionTools.Children.Add(Button("Select column", SelectColumn));
        selectionTools.Children.Add(Button("Copy to row", CopyToRow));
        selectionTools.Children.Add(Button("Copy to column", CopyToColumn));
        selectionTools.Children.Add(new TextBlock
        {
            Text = "Ctrl+drag selects cells; copy uses the focused cell and includes text + formatting.",
            Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 4, 4, 4)
        });
        DockPanel.SetDock(selectionTools, Dock.Top); root.Children.Add(selectionTools);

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

        var formatting = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        formatting.Children.Add(Label("Font"));
        foreach (var family in Fonts.SystemFontFamilies.OrderBy(family => family.Source, StringComparer.OrdinalIgnoreCase))
            _fontFamily.Items.Add(family.Source);
        if (!_fontFamily.Items.Contains(TableTextStyle.DefaultFontFamily))
            _fontFamily.Items.Insert(0, TableTextStyle.DefaultFontFamily);
        formatting.Children.Add(_fontFamily);
        formatting.Children.Add(_bold);
        formatting.Children.Add(_italic);
        formatting.Children.Add(_colorButton);
        formatting.Children.Add(Button("Use project default", ClearStyle));
        formatting.Children.Add(_styleStatus);
        DockPanel.SetDock(formatting, Dock.Top); root.Children.Add(formatting);
        _fontFamily.SelectionChanged += (_, _) => ApplyTextStyle();
        _fontFamily.LostKeyboardFocus += (_, _) => ApplyTextStyle();
        _fontFamily.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
        {
            if (!_updatingStyleControls && !_rebuilding) _fontDirty = true;
        }), true);
        _bold.Checked += (_, _) => ApplyTextStyle(); _bold.Unchecked += (_, _) => ApplyTextStyle();
        _italic.Checked += (_, _) => ApplyTextStyle(); _italic.Unchecked += (_, _) => ApplyTextStyle();
        _colorButton.Click += (_, _) => ChooseColor();

        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var create = Button(isEdit ? "Save revisions" : "Create table", Create); create.IsDefault = true; create.Padding = new Thickness(14, 7, 14, 7);
        actions.Children.Add(create);
        actions.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(6, 0, 0, 0) });
        DockPanel.SetDock(actions, Dock.Right); footer.Children.Add(actions);
        footer.Children.Add(_status); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);

        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, CanContentScroll = false };
        scroll.Content = new Border { Child = _grid, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        root.Children.Add(scroll);
        _grid.PreviewMouseLeftButtonDown += GridMouseDown;
        _grid.PreviewMouseMove += RangeMouseMove;
        _grid.PreviewMouseLeftButtonUp += RangeMouseUp;
        _grid.LostMouseCapture += (_, _) => { if (_rangeSelecting) EndRangeSelection(); };
        Closing += (_, _) => { if (Mouse.Captured == _grid) _grid.ReleaseMouseCapture(); ReadColumnWidths(); ReadRowHeights(); };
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
        _rangeSelecting = false; _hasRangeSelection = false;
        if (Mouse.Captured == _grid) _grid.ReleaseMouseCapture();
        try
        {
            _grid.Children.Clear(); _grid.ColumnDefinitions.Clear(); _grid.RowDefinitions.Clear(); _editors.Clear();
            var scale = _model.ScaleFactor;
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RowHeaderWidth, GridUnitType.Pixel), MinWidth = RowHeaderWidth });
            foreach (var width in _model.ColumnWidths)
                _grid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(width * scale, GridUnitType.Pixel),
                    MinWidth = TableModel.MinColumnWidth * scale, MaxWidth = TableModel.MaxColumnWidth * scale
                });
            _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ColumnHeaderHeight, GridUnitType.Pixel), MinHeight = ColumnHeaderHeight });
            foreach (var height in _model.RowHeights)
                _grid.RowDefinitions.Add(new RowDefinition
                {
                    Height = new GridLength(height * scale, GridUnitType.Pixel),
                    MinHeight = TableModel.MinRowHeight * scale, MaxHeight = TableModel.MaxRowHeight * scale
                });
            AddHeaderCell("", 0, 0, isRow: true, index: -1);
            for (var column = 0; column < _model.ColumnCount; column++)
                AddHeaderCell(ColumnLabel(column), 0, column + 1, isRow: false, index: column);
            for (var row = 0; row < _model.RowCount; row++)
                AddHeaderCell((row + 1).ToString(CultureInfo.InvariantCulture), row + 1, 0, isRow: true, index: row);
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
                    var style = cell.GetEffectiveStyle();
                    var editor = new TextBox
                    {
                        Text = cell.Text, AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.Wrap,
                        TextAlignment = Horizontal(cell.HorizontalAlignment), VerticalContentAlignment = Vertical(cell.VerticalAlignment),
                        Margin = new Thickness(2 * scale), Padding = new Thickness(5 * scale, 3 * scale, 5 * scale, 3 * scale), BorderThickness = new Thickness(1),
                        BorderBrush = Brushes.LightGray, Background = Brushes.White, Foreground = TextBrush(style.Color),
                        FontFamily = new FontFamily(style.FontFamily),
                        FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal,
                        FontStyle = style.Italic ? FontStyles.Italic : FontStyles.Normal,
                        FontSize = 14 * scale, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                    };
                    Grid.SetRow(editor, row + 1); Grid.SetColumn(editor, column + 1); Panel.SetZIndex(editor, 1);
                    editor.PreviewKeyDown += (_, e) => HandleEditorKey(e);
                    editor.GotKeyboardFocus += (_, _) =>
                    {
                        if (_rangeSelecting || _hasRangeSelection) return;
                        _selectedRow = cellRow; _selectedColumn = cellColumn;
                        UpdateStyleControls(); UpdateStatus();
                    };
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
            // Resize handles live in the header bands, away from editable cell
            // surfaces. Each divider adjusts the adjacent pair like a spreadsheet.
            for (var column = 0; column < _model.ColumnCount - 1; column++)
            {
                var splitter = new GridSplitter
                {
                    Width = ResizeHandleSize, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch,
                    ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent,
                    ShowsPreview = true, Cursor = Cursors.SizeWE, ToolTip = "Drag to resize these columns",
                    Background = new SolidColorBrush(Color.FromArgb(70, 80, 100, 130))
                };
                Grid.SetRow(splitter, 0); Grid.SetColumn(splitter, column + 2); Panel.SetZIndex(splitter, 10);
                splitter.DragCompleted += (_, _) => { ReadColumnWidths(); UpdateStatus(); };
                _grid.Children.Add(splitter);
            }
            for (var row = 0; row < _model.RowCount - 1; row++)
            {
                var splitter = new GridSplitter
                {
                    Height = ResizeHandleSize, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top,
                    ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent,
                    ShowsPreview = true, Cursor = Cursors.SizeNS, ToolTip = "Drag to resize these rows",
                    Background = new SolidColorBrush(Color.FromArgb(70, 80, 100, 130))
                };
                Grid.SetRow(splitter, row + 2); Grid.SetColumn(splitter, 0); Panel.SetZIndex(splitter, 10);
                splitter.DragCompleted += (_, _) =>
                {
                    ReadRowHeights(); _model.FixedRowHeights = true; UpdateStatus();
                };
                _grid.Children.Add(splitter);
            }
            UpdateStatus();
        }
        finally { _rebuilding = false; }
        UpdateSelectionVisuals();
        UpdateStyleControls();
    }

    private static string ColumnLabel(int index)
    {
        var label = "";
        for (var value = index + 1; value > 0; value = (value - 1) / 26)
            label = (char)('A' + (value - 1) % 26) + label;
        return label;
    }

    private void AddHeaderCell(string text, int row, int column, bool isRow, int index)
    {
        var label = new TextBlock
        {
            Text = text, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        var header = new Border
        {
            Child = label, Background = Brushes.Gainsboro, BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(4),
            Cursor = index < 0 ? Cursors.Arrow : Cursors.SizeAll, AllowDrop = index >= 0,
            ToolTip = index < 0 ? null : $"Drag to move {(isRow ? "row" : "column")}"
        };
        Grid.SetRow(header, row); Grid.SetColumn(header, column); Panel.SetZIndex(header, 5);
        if (index >= 0)
        {
            header.PreviewMouseLeftButtonDown += (_, e) =>
            {
                var point = e.GetPosition(header);
                // The left edge of a column header and top edge of a row header
                // are the resize grip. Do not start a reorder drag from that strip.
                if ((isRow && point.Y <= ResizeHandleSize) || (!isRow && point.X <= ResizeHandleSize)) return;
                _headerDragIndex = index; _headerDragIsRow = isRow;
                _headerDragStart = point; _headerDragArmed = true; _headerDragStarted = false;
            };
            header.PreviewMouseMove += (_, e) =>
            {
                if (!_headerDragArmed || !_headerDragIsRow.Equals(isRow) || _headerDragIndex != index ||
                    e.LeftButton != MouseButtonState.Pressed || _headerDragStarted) return;
                var point = e.GetPosition(header);
                if (Math.Abs(point.X - _headerDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(point.Y - _headerDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                _headerDragStarted = true;
                var data = new DataObject(isRow ? "SmoothRoute.Table.Row" : "SmoothRoute.Table.Column", index);
                DragDrop.DoDragDrop(header, data, DragDropEffects.Move);
                _headerDragArmed = false;
            };
            header.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (_headerDragArmed && !_headerDragStarted)
                {
                    if (isRow) SelectWholeRow(index); else SelectWholeColumn(index);
                }
                _headerDragArmed = false; _headerDragIndex = -1;
                e.Handled = true;
            };
            header.DragOver += (_, e) =>
            {
                var format = isRow ? "SmoothRoute.Table.Row" : "SmoothRoute.Table.Column";
                e.Effects = e.Data.GetDataPresent(format) ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            header.Drop += (_, e) =>
            {
                var format = isRow ? "SmoothRoute.Table.Row" : "SmoothRoute.Table.Column";
                if (!e.Data.GetDataPresent(format)) return;
                var source = (int)e.Data.GetData(format)!;
                try
                {
                    if (isRow)
                    {
                        _model.MoveRow(source, index); _selectedRow = index;
                    }
                    else
                    {
                        _model.MoveColumn(source, index); _selectedColumn = index;
                    }
                    _headerDragArmed = false;
                    Rebuild();
                    if (isRow) SelectWholeRow(index); else SelectWholeColumn(index);
                }
                catch (Exception ex) { _status.Text = "Could not move table item: " + ex.Message; }
                e.Handled = true;
            };
        }
        _grid.Children.Add(header);
    }

    private void SelectWholeRow(int row)
    {
        _selectedRow = Math.Clamp(row, 0, _model.RowCount - 1);
        _rangeAnchorRow = _rangeFocusRow = _selectedRow;
        _rangeAnchorColumn = 0; _rangeFocusColumn = _model.ColumnCount - 1;
        _hasRangeSelection = true; _rangeSelecting = false;
        UpdateRangeSelection();
    }

    private void SelectWholeColumn(int column)
    {
        _selectedColumn = Math.Clamp(column, 0, _model.ColumnCount - 1);
        _rangeAnchorColumn = _rangeFocusColumn = _selectedColumn;
        _rangeAnchorRow = 0; _rangeFocusRow = _model.RowCount - 1;
        _hasRangeSelection = true; _rangeSelecting = false;
        UpdateRangeSelection();
    }

    private void ReadColumnWidths()
    {
        if (!IsLoaded) return;
        for (var column = 0; column < _model.ColumnCount; column++)
        {
            var actual = _grid.ColumnDefinitions[column + 1].ActualWidth / _model.ScaleFactor;
            if (actual > 0) _model.ResizeColumn(column, actual);
        }
    }

    private void ReadRowHeights()
    {
        if (!IsLoaded) return;
        for (var row = 0; row < _model.RowCount; row++)
        {
            var actual = _grid.RowDefinitions[row + 1].ActualHeight / _model.ScaleFactor;
            if (actual > 0) _model.ResizeRow(row, actual);
        }
    }

    private void SelectCell(int row, int column)
    {
        _hasRangeSelection = false; _rangeSelecting = false;
        _selectedRow = Math.Clamp(row, 0, _model.RowCount - 1); _selectedColumn = Math.Clamp(column, 0, _model.ColumnCount - 1);
        UpdateSelectionVisuals();
        _editors[_selectedRow][_selectedColumn].Focus(); UpdateStyleControls(); UpdateStatus();
    }

    private (int RowStart, int RowEnd, int ColumnStart, int ColumnEnd) SelectedBounds
    {
        get
        {
            if (!_hasRangeSelection)
                return (_selectedRow, _selectedRow, _selectedColumn, _selectedColumn);
            return (Math.Min(_rangeAnchorRow, _rangeFocusRow), Math.Max(_rangeAnchorRow, _rangeFocusRow),
                Math.Min(_rangeAnchorColumn, _rangeFocusColumn), Math.Max(_rangeAnchorColumn, _rangeFocusColumn));
        }
    }

    private void ForEachSelectedCell(Action<int, int> action)
    {
        var bounds = SelectedBounds;
        for (var row = bounds.RowStart; row <= bounds.RowEnd; row++)
            for (var column = bounds.ColumnStart; column <= bounds.ColumnEnd; column++)
                action(row, column);
    }

    private void UpdateSelectionVisuals()
    {
        var bounds = SelectedBounds;
        for (var row = 0; row < _editors.Count; row++)
        for (var column = 0; column < _editors[row].Count; column++)
        {
            var selected = _hasRangeSelection && row >= bounds.RowStart && row <= bounds.RowEnd &&
                column >= bounds.ColumnStart && column <= bounds.ColumnEnd;
            var editor = _editors[row][column];
            editor.Background = selected ? Brushes.AliceBlue : Brushes.White;
            editor.BorderBrush = selected ? Brushes.DodgerBlue : Brushes.LightGray;
            editor.BorderThickness = new Thickness(selected ? 2 : 1);
        }
    }

    private void UpdateRangeSelection()
    {
        UpdateSelectionVisuals(); UpdateStyleControls(); UpdateStatus();
    }

    private void ClearRangeSelection()
    {
        _hasRangeSelection = false; _rangeSelecting = false;
        if (Mouse.Captured == _grid) _grid.ReleaseMouseCapture();
        UpdateSelectionVisuals();
        if (!_rebuilding) UpdateStatus();
    }

    private void SelectEntireTable()
    {
        _rangeAnchorRow = 0; _rangeAnchorColumn = 0;
        _rangeFocusRow = _model.RowCount - 1; _rangeFocusColumn = _model.ColumnCount - 1;
        _hasRangeSelection = true; _rangeSelecting = false;
        UpdateRangeSelection();
    }

    private void SelectRow()
    {
        _rangeAnchorRow = _rangeFocusRow = _selectedRow;
        _rangeAnchorColumn = 0; _rangeFocusColumn = _model.ColumnCount - 1;
        _hasRangeSelection = true; _rangeSelecting = false;
        UpdateRangeSelection();
    }

    private void SelectColumn()
    {
        _rangeAnchorColumn = _rangeFocusColumn = _selectedColumn;
        _rangeAnchorRow = 0; _rangeFocusRow = _model.RowCount - 1;
        _hasRangeSelection = true; _rangeSelecting = false;
        UpdateRangeSelection();
    }

    private void GridMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        var point = e.GetPosition(_grid);
        if (point.X < RowHeaderWidth || point.Y < ColumnHeaderHeight) return;
        var cell = CellAtGridPoint(point);
        BeginCellMouse(e, cell.Row, cell.Column);
    }

    private void BeginCellMouse(MouseButtonEventArgs e, int row, int column)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            if (_hasRangeSelection) ClearRangeSelection();
            return;
        }
        _rangeSelecting = true; _hasRangeSelection = true;
        _rangeAnchorRow = row; _rangeAnchorColumn = column;
        _rangeFocusRow = row; _rangeFocusColumn = column;
        _selectedRow = row; _selectedColumn = column;
        _grid.CaptureMouse();
        UpdateRangeSelection();
        e.Handled = true;
    }

    private void HandleEditorKey(KeyEventArgs e)
    {
        if (!_hasRangeSelection) return;
        if (e.Key is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)
            ClearRangeSelection();
    }

    private (int Row, int Column) CellAtGridPoint(Point point)
    {
        var x = Math.Max(0, point.X - RowHeaderWidth); var y = Math.Max(0, point.Y - ColumnHeaderHeight);
        var column = _model.ColumnCount - 1; var edge = 0d;
        for (var index = 1; index < _grid.ColumnDefinitions.Count; index++)
        {
            edge += _grid.ColumnDefinitions[index].ActualWidth;
            if (x <= edge) { column = index - 1; break; }
        }
        var row = _model.RowCount - 1; edge = 0d;
        for (var index = 1; index < _grid.RowDefinitions.Count; index++)
        {
            edge += _grid.RowDefinitions[index].ActualHeight;
            if (y <= edge) { row = index - 1; break; }
        }
        return (row, column);
    }

    private void RangeMouseMove(object sender, MouseEventArgs e)
    {
        if (!_rangeSelecting) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndRangeSelection(); e.Handled = true; return;
        }
        var point = e.GetPosition(_grid);
        var cell = CellAtGridPoint(point);
        if (cell.Row != _rangeFocusRow || cell.Column != _rangeFocusColumn)
        {
            _rangeFocusRow = cell.Row; _rangeFocusColumn = cell.Column;
            UpdateSelectionVisuals(); UpdateStatus();
        }
        e.Handled = true;
    }

    private void RangeMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_rangeSelecting) return;
        EndRangeSelection(); e.Handled = true;
    }

    private void EndRangeSelection()
    {
        _rangeSelecting = false;
        if (Mouse.Captured == _grid) _grid.ReleaseMouseCapture();
        UpdateSelectionVisuals(); UpdateStatus();
    }

    private void CopyToRow()
    {
        try
        {
            var sourceRow = _selectedRow; var sourceColumn = _selectedColumn;
            _model.CopyCellToRow(sourceRow, sourceColumn);
            Rebuild();
            _status.Text = $"Copied cell {sourceRow + 1},{sourceColumn + 1} to row {sourceRow + 1} (text and formatting).";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private void CopyToColumn()
    {
        try
        {
            var sourceRow = _selectedRow; var sourceColumn = _selectedColumn;
            _model.CopyCellToColumn(sourceRow, sourceColumn);
            Rebuild();
            _status.Text = $"Copied cell {sourceRow + 1},{sourceColumn + 1} to column {sourceColumn + 1} (text and formatting).";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Information); }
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
        ForEachSelectedCell((row, column) =>
        {
            var cell = _model.Cell(row, column);
            _model.SetAlignment(row, column, alignment, cell.VerticalAlignment);
            _editors[row][column].TextAlignment = Horizontal(alignment);
        });
        UpdateStatus();
    }

    private void AlignVertical(TableVerticalAlignment alignment)
    {
        ForEachSelectedCell((row, column) =>
        {
            var cell = _model.Cell(row, column);
            _model.SetAlignment(row, column, cell.HorizontalAlignment, alignment);
            _editors[row][column].VerticalContentAlignment = Vertical(alignment);
        });
        UpdateStatus();
    }

    private bool ApplyTextStyle()
    {
        if (_rebuilding || _updatingStyleControls) return true;
        try
        {
            var style = new TableTextStyle
            {
                FontFamily = _fontFamily.Text.Trim(), Color = _selectedColor,
                Bold = _bold.IsChecked == true, Italic = _italic.IsChecked == true
            };
            style.Validate();
            _ = new FontFamily(style.FontFamily); // Validate the WPF font name before changing the model.
            ForEachSelectedCell((row, column) =>
            {
                _model.SetStyle(row, column, style);
                ApplyEditorStyle(_editors[row][column], style);
            });
            _fontDirty = false;
            UpdateStyleControls();
            UpdateStatus();
            return true;
        }
        catch (Exception ex)
        {
            _status.Text = "Font style was not applied: " + ex.Message;
            return false;
        }
    }

    private void ChooseColor()
    {
        if (_fontDirty && !ApplyTextStyle()) return;
        var cell = _model.Cell(_selectedRow, _selectedColumn);
        var dialog = new TableColorWindow(this, RgbColor(cell.GetEffectiveStyle().Color));
        if (dialog.ShowDialog() != true) return;
        try
        {
            var color = RgbValue(dialog.SelectedColor);
            ForEachSelectedCell((row, column) =>
            {
                var style = _model.Cell(row, column).GetEffectiveStyle();
                style.IsLegacyDefault = false;
                style.Color = color;
                _model.SetStyle(row, column, style);
                ApplyEditorStyle(_editors[row][column], style);
            });
            UpdateStyleControls(); UpdateStatus();
        }
        catch (Exception ex) { _status.Text = "Text color was not applied: " + ex.Message; }
    }

    private void ClearStyle()
    {
        if (_rebuilding || _updatingStyleControls) return;
        try
        {
            var style = new TableTextStyle();
            ForEachSelectedCell((row, column) =>
            {
                _model.SetStyle(row, column, null);
                ApplyEditorStyle(_editors[row][column], style);
            });
            _fontDirty = false;
            UpdateStyleControls(); UpdateStatus();
        }
        catch (Exception ex) { _status.Text = "Default style could not be restored: " + ex.Message; }
    }

    private static void ApplyEditorStyle(TextBox editor, TableTextStyle style)
    {
        editor.Foreground = TextBrush(style.Color);
        editor.FontFamily = new FontFamily(style.FontFamily);
        editor.FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
        editor.FontStyle = style.Italic ? FontStyles.Italic : FontStyles.Normal;
    }

    private void UpdateStyleControls()
    {
        if (_rebuilding || _updatingStyleControls || _editors.Count == 0 ||
            _selectedRow >= _model.RowCount || _selectedColumn >= _model.ColumnCount) return;
        _updatingStyleControls = true;
        try
        {
            var cell = _model.Cell(_selectedRow, _selectedColumn);
            var style = cell.GetEffectiveStyle();
            _selectedColor = style.Color;
            _fontFamily.Text = style.FontFamily;
            _bold.IsChecked = style.Bold;
            _italic.IsChecked = style.Italic;
            _colorButton.Content = $"Text color #{style.Color:X6}";
            _colorButton.Background = new SolidColorBrush(RgbColor(style.Color));
            _colorButton.Foreground = ContrastingBrush(RgbColor(style.Color));
            _styleStatus.Text = cell.Style is null ? "Default / project style"
                : cell.Style.IsLegacyDefault ? "Legacy default" : "Custom cell style";
            _fontDirty = false;
        }
        finally { _updatingStyleControls = false; }
    }

    private static Brush TextBrush(int rgb) => new SolidColorBrush(RgbColor(rgb));

    private static Color RgbColor(int rgb) => Color.FromRgb((byte)((rgb >> 16) & 0xff), (byte)((rgb >> 8) & 0xff), (byte)(rgb & 0xff));

    private static int RgbValue(Color color) => (color.R << 16) | (color.G << 8) | color.B;

    private static Brush ContrastingBrush(Color color)
    {
        var luminance = color.R * 0.299 + color.G * 0.587 + color.B * 0.114;
        return luminance > 150 ? Brushes.Black : Brushes.White;
    }

    private void Create()
    {
        if (_fontDirty && !ApplyTextStyle()) return;
        ReadColumnWidths();
        try { _model.Validate(); DialogResult = true; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void UpdateStatus()
    {
        var selection = "";
        if (_hasRangeSelection)
        {
            var bounds = SelectedBounds;
            selection = $" · selected {bounds.RowEnd - bounds.RowStart + 1}×{bounds.ColumnEnd - bounds.ColumnStart + 1} cells";
        }
        _status.Text = $"{_model.RowCount} rows × {_model.ColumnCount} columns · focused cell {_selectedRow + 1},{_selectedColumn + 1}{selection} · Ctrl+drag selects; copy buttons duplicate text + formatting.";
    }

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
