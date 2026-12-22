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
    private readonly ComboBox _fontSize = new()
    {
        IsEditable = true, MinWidth = 64, MaxWidth = 88, VerticalContentAlignment = VerticalAlignment.Center,
        Background = Brushes.White, Foreground = Brushes.Black,
        ToolTip = "Font size at 100% whole-table scale"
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
    private readonly Button _fillHandle = new()
    {
        Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom, Focusable = false,
        Background = Brushes.DodgerBlue, BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
        Cursor = Cursors.Hand, ToolTip = "Drag to fill copied content and formatting"
    };
    private static readonly Brush FillPreviewBrush = new SolidColorBrush(Color.FromRgb(255, 240, 195));
    private bool _fillDragging;
    private int _fillSourceRow;
    private int _fillSourceColumn;
    private int _fillSourceRows;
    private int _fillSourceColumns;
    private (int MinRow, int MaxRow, int MinColumn, int MaxColumn)? _fillTarget;
    private List<List<TableCell>>? _clipboardCells;
    private bool _rangeSelecting;
    private bool _hasRangeSelection;
    private int _rangeAnchorRow;
    private int _rangeAnchorColumn;
    private int _rangeFocusRow;
    private int _rangeFocusColumn;
    // Fit-to-content shortcut: Alt+H, then O, then I (each step within
    // FitSequenceTimeoutMs of the previous, like Tab-then-letter in the
    // routing pad). Step 0 is idle, 1 waits for O, 2 waits for I.
    private const long FitSequenceTimeoutMs = 1200;
    private int _fitSequenceStep;
    private long _fitSequenceAt;
    // Editor cell chrome in editor pixels, matching Rebuild: Margin 2*scale
    // per side + Padding 5*scale/3*scale per side + 1px border per side.
    // Fit adds a small buffer so fitted cells show no scrollbar.
    private const double FitBufferPixels = 4;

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
        heading.Children.Add(new TextBlock { Text = "Type in any cell. Ctrl+drag selects cells; drag header bodies to reorder rows or columns, and drag header edges to resize adjacent rows or columns. Double-click a row header to equalize all row heights, a column header to equalize all column widths, or a divider to equalize its two neighbours. Alt+H, then O, then I fits all rows and columns to content. Resizing keeps the font size and allows text to wrap or overflow. Scale the whole table below. Drag the blue handle at the bottom-right of the focused cell or selection to fill neighbouring cells with copied content and formatting; Ctrl+C and Ctrl+V copy and paste cells. After saving, drag it in Revit; reopen it with Table → Edit existing table.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 0) });
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);

        // Minimalist toolbar: table structure/scale and text modifications
        // each hide behind their own expanding panel (one at a time), the
        // text color button stays visible on its own, and select-plus-fill
        // actions share a single menu button.
        var tablePanel = new StackPanel { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        var textPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var tableButton = new Button { Content = "Table properties ▾", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 2, 5, 2) };
        var textButton = new Button { Content = "Text modifications ▾", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 2, 5, 2) };
        var selectFillButton = new Button { Content = "Select / Fill ▾", Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 2, 5, 2) };
        var selectMenu = new ContextMenu();
        void AddMenuItem(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            selectMenu.Items.Add(item);
        }
        AddMenuItem("Select all table", SelectEntireTable);
        AddMenuItem("Select row", SelectRow);
        AddMenuItem("Select column", SelectColumn);
        selectMenu.Items.Add(new Separator());
        AddMenuItem("Fill row with focused cell", CopyToRow);
        AddMenuItem("Fill column with focused cell", CopyToColumn);
        selectFillButton.ContextMenu = selectMenu;
        selectFillButton.Click += (_, _) =>
        {
            selectMenu.PlacementTarget = selectFillButton;
            selectMenu.IsOpen = true;
        };
        tableButton.Click += (_, _) => TogglePanel(tablePanel, tableButton, "Table properties", textPanel, textButton, "Text modifications");
        textButton.Click += (_, _) => TogglePanel(textPanel, textButton, "Text modifications", tablePanel, tableButton, "Table properties");
        toolbar.Children.Add(tableButton);
        toolbar.Children.Add(textButton);
        toolbar.Children.Add(_colorButton);
        toolbar.Children.Add(selectFillButton);
        toolbar.Children.Add(new TextBlock
        {
            Text = "Ctrl+drag selects cells; drag the blue fill handle, or Ctrl+C/Ctrl+V, to copy content and formatting between cells.",
            Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 4, 4, 4)
        });
        DockPanel.SetDock(toolbar, Dock.Top); root.Children.Add(toolbar);
        DockPanel.SetDock(tablePanel, Dock.Top); root.Children.Add(tablePanel);
        DockPanel.SetDock(textPanel, Dock.Top); root.Children.Add(textPanel);

        var structure = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        structure.Children.Add(Button("＋ Add row", AddRow));
        structure.Children.Add(Button("＋ Add column", AddColumn));
        structure.Children.Add(Button("− Remove row", RemoveRow));
        structure.Children.Add(Button("− Remove column", RemoveColumn));
        tablePanel.Children.Add(structure);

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
        tablePanel.Children.Add(sizing);

        var equalize = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        equalize.Children.Add(Label("Equalize spacing"));
        var equalizeRows = Button("Equalize row heights", EqualizeSelectedRows);
        equalizeRows.ToolTip = "Make the selected rows the same height (or all rows when fewer than two are selected). Double-click a row header to equalize all rows.";
        var equalizeColumns = Button("Equalize column widths", EqualizeSelectedColumns);
        equalizeColumns.ToolTip = "Make the selected columns the same width (or all columns when fewer than two are selected). Double-click a column header to equalize all columns.";
        equalize.Children.Add(equalizeRows);
        equalize.Children.Add(equalizeColumns);
        tablePanel.Children.Add(equalize);

        var fit = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        fit.Children.Add(Label("Fit to content"));
        var fitRows = Button("Fit row heights", FitSelectedRows);
        fitRows.ToolTip = "Grow/shrink the selected rows to fit their wrapped text (or all rows when nothing is selected). Alt+H, then O, then I fits all rows and columns.";
        var fitColumns = Button("Fit column widths", FitSelectedColumns);
        fitColumns.ToolTip = "Grow/shrink the selected columns to fit their longest line (or all columns when nothing is selected). Alt+H, then O, then I fits all rows and columns.";
        var fitAll = Button("Fit all to content", FitAllToContent);
        fitAll.ToolTip = "Fit all column widths to their longest line, then all row heights to the wrapped text. Shortcut: Alt+H, then O, then I.";
        fit.Children.Add(fitRows);
        fit.Children.Add(fitColumns);
        fit.Children.Add(fitAll);
        tablePanel.Children.Add(fit);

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
        textPanel.Children.Add(alignment);

        var formatting = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        formatting.Children.Add(Label("Font"));
        foreach (var family in Fonts.SystemFontFamilies.OrderBy(family => family.Source, StringComparer.OrdinalIgnoreCase))
            _fontFamily.Items.Add(family.Source);
        if (!_fontFamily.Items.Contains(TableTextStyle.DefaultFontFamily))
            _fontFamily.Items.Insert(0, TableTextStyle.DefaultFontFamily);
        formatting.Children.Add(_fontFamily);
        formatting.Children.Add(Label("Size"));
        foreach (var size in new[] { 6d, 7, 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 40, 48, 54, 60, 72 })
            _fontSize.Items.Add(FormatFontSize(size));
        formatting.Children.Add(_fontSize);
        formatting.Children.Add(_bold);
        formatting.Children.Add(_italic);
        formatting.Children.Add(Button("Use project default", ClearStyle));
        formatting.Children.Add(_styleStatus);
        textPanel.Children.Add(formatting);
        _fontFamily.SelectionChanged += (_, _) => ApplyTextStyle();
        _fontFamily.LostKeyboardFocus += (_, _) => ApplyTextStyle();
        _fontFamily.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
        {
            if (!_updatingStyleControls && !_rebuilding) _fontDirty = true;
        }), true);
        _fontSize.SelectionChanged += (_, _) => ApplyTextStyle();
        _fontSize.LostKeyboardFocus += (_, _) => ApplyTextStyle();
        _fontSize.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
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
        _grid.LostMouseCapture += (_, _) =>
        {
            if (_rangeSelecting) EndRangeSelection();
            else if (_fillDragging) CancelFillDrag();
        };
        _fillHandle.PreviewMouseLeftButtonDown += FillHandleMouseDown;
        _fillHandle.PreviewMouseMove += FillHandleMouseMove;
        _fillHandle.PreviewMouseLeftButtonUp += FillHandleMouseUp;
        PreviewKeyDown += (_, e) => { if (HandleCellClipboardKey(e) || HandleFitSequenceKey(e)) e.Handled = true; };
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

    // Accordion toolbar panels: expanding one collapses the other so the
    // editor grid keeps as much room as possible.
    private static void TogglePanel(StackPanel panel, Button button, string label,
        StackPanel otherPanel, Button otherButton, string otherLabel)
    {
        var show = panel.Visibility != Visibility.Visible;
        panel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        button.Content = label + (show ? " ▴" : " ▾");
        if (!show) return;
        otherPanel.Visibility = Visibility.Collapsed;
        otherButton.Content = otherLabel + " ▾";
    }

    private void Rebuild()
    {
        _rebuilding = true;
        _rangeSelecting = false; _hasRangeSelection = false;
        CancelFitSequence();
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
                        FontSize = style.FontSize * scale, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                    };
                    Grid.SetRow(editor, row + 1); Grid.SetColumn(editor, column + 1); Panel.SetZIndex(editor, 1);
                    editor.PreviewKeyDown += (_, e) => HandleEditorKey(e);
                    editor.GotKeyboardFocus += (_, _) =>
                    {
                        if (_rangeSelecting || _hasRangeSelection) return;
                        _selectedRow = cellRow; _selectedColumn = cellColumn;
                        PlaceFillHandle();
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
                var splitterColumn = column;
                var splitter = new GridSplitter
                {
                    Width = ResizeHandleSize, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch,
                    ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent,
                    ShowsPreview = true, Cursor = Cursors.SizeWE, ToolTip = "Drag to resize these columns · Double-click to equalize these two columns",
                    Background = new SolidColorBrush(Color.FromArgb(70, 80, 100, 130))
                };
                Grid.SetRow(splitter, 0); Grid.SetColumn(splitter, column + 2); Panel.SetZIndex(splitter, 10);
                splitter.DragCompleted += (_, _) => { ReadColumnWidths(); UpdateStatus(); };
                splitter.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount != 2) return;
                    e.Handled = true;
                    EqualizeColumns(splitterColumn, splitterColumn + 1, $"columns {ColumnLabel(splitterColumn)} and {ColumnLabel(splitterColumn + 1)}");
                };
                _grid.Children.Add(splitter);
            }
            for (var row = 0; row < _model.RowCount - 1; row++)
            {
                var splitterRow = row;
                var splitter = new GridSplitter
                {
                    Height = ResizeHandleSize, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top,
                    ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent,
                    ShowsPreview = true, Cursor = Cursors.SizeNS, ToolTip = "Drag to resize these rows · Double-click to equalize these two rows",
                    Background = new SolidColorBrush(Color.FromArgb(70, 80, 100, 130))
                };
                Grid.SetRow(splitter, row + 2); Grid.SetColumn(splitter, 0); Panel.SetZIndex(splitter, 10);
                splitter.DragCompleted += (_, _) =>
                {
                    ReadRowHeights(); _model.FixedRowHeights = true; UpdateStatus();
                };
                splitter.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount != 2) return;
                    e.Handled = true;
                    EqualizeRows(splitterRow, splitterRow + 1, $"rows {splitterRow + 1} and {splitterRow + 2}");
                };
                _grid.Children.Add(splitter);
            }
            Panel.SetZIndex(_fillHandle, 20);
            _grid.Children.Add(_fillHandle);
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
            ToolTip = index < 0
                ? "Double-click to equalize all row heights and column widths"
                : isRow
                    ? "Drag to move row · Double-click to equalize all row heights"
                    : "Drag to move column · Double-click to equalize all column widths"
        };
        Grid.SetRow(header, row); Grid.SetColumn(header, column); Panel.SetZIndex(header, 5);
        if (index < 0)
        {
            header.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount != 2) return;
                e.Handled = true;
                EqualizeAllRowsAndColumns();
            };
        }
        if (index >= 0)
        {
            header.PreviewMouseLeftButtonDown += (_, e) =>
            {
                // Double-click equalizes spacing instead of starting a
                // reorder drag. It fires on the second press, so the first
                // press already selected the row/column; equalize all rows
                // or columns regardless of that single-item selection.
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    _headerDragArmed = false; _headerDragIndex = -1;
                    if (isRow) EqualizeRows(0, _model.RowCount - 1, "all rows");
                    else EqualizeColumns(0, _model.ColumnCount - 1, "all columns");
                    return;
                }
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
        PlaceFillHandle();
    }

    private void PlaceFillHandle()
    {
        if (_editors.Count == 0) return;
        var bounds = SelectedBounds;
        Grid.SetRow(_fillHandle, bounds.RowEnd + 1);
        Grid.SetColumn(_fillHandle, bounds.ColumnEnd + 1);
    }

    private void FocusEditor(int row, int column)
    {
        if (row < 0 || row >= _editors.Count || column < 0 || column >= _editors[row].Count) return;
        _editors[row][column].Focus();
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
        // The fill handle starts its own drag in FillHandleMouseDown; without
        // this, starting a fill drag would first clear the source selection.
        if (e.OriginalSource == _fillHandle) return;
        CancelFitSequence();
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

    // Excel-style fill handle: drag the handle at the bottom-right corner of
    // the focused cell/selection over neighbouring cells (a row or column in
    // any direction, or a rectangle toward a corner) to copy the source
    // cells' content and formatting into them.
    private void FillHandleMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _editors.Count == 0) return;
        var bounds = SelectedBounds;
        _fillSourceRow = bounds.RowStart; _fillSourceColumn = bounds.ColumnStart;
        _fillSourceRows = bounds.RowEnd - bounds.RowStart + 1;
        _fillSourceColumns = bounds.ColumnEnd - bounds.ColumnStart + 1;
        _fillDragging = true;
        _fillTarget = (MinRow: bounds.RowStart, MaxRow: bounds.RowEnd, MinColumn: bounds.ColumnStart, MaxColumn: bounds.ColumnEnd);
        if (!_fillHandle.CaptureMouse())
        {
            _fillDragging = false; _fillTarget = null;
            return;
        }
        UpdateFillPreview();
        e.Handled = true;
    }

    private void FillHandleMouseMove(object sender, MouseEventArgs e)
    {
        if (!_fillDragging || e.LeftButton != MouseButtonState.Pressed) return;
        var cell = CellAtGridPoint(e.GetPosition(_grid));
        var target = (
            MinRow: Math.Min(_fillSourceRow, cell.Row),
            MaxRow: Math.Max(_fillSourceRow + _fillSourceRows - 1, cell.Row),
            MinColumn: Math.Min(_fillSourceColumn, cell.Column),
            MaxColumn: Math.Max(_fillSourceColumn + _fillSourceColumns - 1, cell.Column));
        if (_fillTarget is { } current && current == target) return;
        _fillTarget = target;
        UpdateFillPreview();
        e.Handled = true;
    }

    private void FillHandleMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_fillDragging) return;
        var target = _fillTarget ?? (MinRow: _fillSourceRow, MaxRow: _fillSourceRow + _fillSourceRows - 1,
            MinColumn: _fillSourceColumn, MaxColumn: _fillSourceColumn + _fillSourceColumns - 1);
        var sourceRow = _fillSourceRow; var sourceColumn = _fillSourceColumn;
        _fillDragging = false; _fillTarget = null;
        _fillHandle.ReleaseMouseCapture();
        var changed = _model.FillCells(sourceRow, sourceColumn, _fillSourceRows, _fillSourceColumns,
            target.MinRow, target.MinColumn,
            target.MaxRow - target.MinRow + 1, target.MaxColumn - target.MinColumn + 1);
        Rebuild();
        if (changed == 0)
        {
            FocusEditor(_selectedRow, _selectedColumn);
            _status.Text = "Nothing to fill: drag the handle over cells outside the selection to copy content and formatting.";
        }
        else
        {
            _selectedRow = target.MinRow; _selectedColumn = target.MinColumn;
            _rangeAnchorRow = target.MinRow; _rangeAnchorColumn = target.MinColumn;
            _rangeFocusRow = target.MaxRow; _rangeFocusColumn = target.MaxColumn;
            _hasRangeSelection = true;
            UpdateRangeSelection();
            FocusEditor(target.MinRow, target.MinColumn);
            _status.Text = $"Filled {changed} {(changed == 1 ? "cell" : "cells")} from {sourceRow + 1},{sourceColumn + 1} with copied content and formatting.";
        }
        e.Handled = true;
    }

    private void UpdateFillPreview()
    {
        if (_fillTarget is not { } target) return;
        UpdateSelectionVisuals();
        for (var row = target.MinRow; row <= target.MaxRow; row++)
        {
            for (var column = target.MinColumn; column <= target.MaxColumn; column++)
            {
                if (row >= _fillSourceRow && row < _fillSourceRow + _fillSourceRows &&
                    column >= _fillSourceColumn && column < _fillSourceColumn + _fillSourceColumns) continue;
                _editors[row][column].Background = FillPreviewBrush;
            }
        }
        var extension = (target.MaxRow - target.MinRow + 1) * (target.MaxColumn - target.MinColumn + 1)
            - _fillSourceRows * _fillSourceColumns;
        _status.Text = extension <= 0
            ? "Fill: drag over more cells to copy content and formatting beyond the selection; release cancels."
            : $"Fill {extension} {(extension == 1 ? "cell" : "cells")} with copied content and formatting — release to fill, Esc cancels.";
    }

    private void CancelFillDrag()
    {
        if (!_fillDragging) return;
        _fillDragging = false; _fillTarget = null;
        UpdateSelectionVisuals(); UpdateStatus();
    }

    // Ctrl+C/Ctrl+V work on whole cells (content + formatting). While text is
    // selected inside a cell, or the clipboard holds only plain text, keys
    // keep their normal TextBox behaviour instead.
    private bool HandleCellClipboardKey(KeyEventArgs e)
    {
        if (_fillDragging && e.Key == Key.Escape)
        {
            CancelFillDrag();
            _fillHandle.ReleaseMouseCapture();
            return true;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return false;
        if (e.Key != Key.C && e.Key != Key.V) return false;
        if (FocusedCellEditor() is null && !_hasRangeSelection) return false;
        return e.Key == Key.C ? TryCopyCells() : TryPasteCells();
    }

    private bool TryCopyCells()
    {
        if (!_hasRangeSelection && FocusedCellEditor() is { SelectedText.Length: > 0 }) return false;
        var bounds = SelectedBounds;
        _clipboardCells = SnapshotCells(bounds.RowStart, bounds.ColumnStart, bounds.RowEnd, bounds.ColumnEnd);
        try { Clipboard.SetText(TabSeparatedText(_clipboardCells)); }
        catch (Exception) { /* The in-editor clipboard above still works. */ }
        _status.Text =
            $"Copied {bounds.RowEnd - bounds.RowStart + 1}×{bounds.ColumnEnd - bounds.ColumnStart + 1} cells (content and formatting). Ctrl+V pastes them.";
        return true;
    }

    private bool TryPasteCells()
    {
        if (_clipboardCells is { } pattern) return ApplyPaste(pattern);
        string? text = null;
        try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); }
        catch (Exception) { /* Fall through to normal text paste. */ }
        return text is not null && ParseTabSeparatedCells(text) is { } parsed && ApplyPaste(parsed);
    }

    private bool ApplyPaste(List<List<TableCell>> pattern)
    {
        if (pattern.Count == 0 || pattern[0].Count == 0) return false;
        var bounds = SelectedBounds;
        var anchorRow = bounds.RowStart; var anchorColumn = bounds.ColumnStart;
        var desiredRows = _hasRangeSelection ? bounds.RowEnd - bounds.RowStart + 1 : pattern.Count;
        var desiredColumns = _hasRangeSelection ? bounds.ColumnEnd - bounds.ColumnStart + 1 : pattern[0].Count;
        var rows = Math.Min(desiredRows, _model.RowCount - anchorRow);
        var columns = Math.Min(desiredColumns, _model.ColumnCount - anchorColumn);
        if (rows <= 0 || columns <= 0) return false;
        var pasted = _model.PasteCells(pattern, anchorRow, anchorColumn, rows, columns);
        Rebuild();
        _selectedRow = anchorRow; _selectedColumn = anchorColumn;
        if (pasted > 1)
        {
            _rangeAnchorRow = anchorRow; _rangeAnchorColumn = anchorColumn;
            _rangeFocusRow = anchorRow + rows - 1; _rangeFocusColumn = anchorColumn + columns - 1;
            _hasRangeSelection = true;
        }
        UpdateRangeSelection();
        FocusEditor(anchorRow, anchorColumn);
        _status.Text = $"Pasted {rows}×{columns} cells (content and formatting)." +
            (rows < desiredRows || columns < desiredColumns
                ? " Paste clipped at the table edge — add rows or columns to fit the rest."
                : "");
        return true;
    }

    private List<List<TableCell>> SnapshotCells(int firstRow, int firstColumn, int lastRow, int lastColumn)
    {
        var snapshot = new List<List<TableCell>>(lastRow - firstRow + 1);
        for (var row = firstRow; row <= lastRow; row++)
        {
            var snapshotRow = new List<TableCell>(lastColumn - firstColumn + 1);
            for (var column = firstColumn; column <= lastColumn; column++)
                snapshotRow.Add(_model.Cell(row, column).Clone());
            snapshot.Add(snapshotRow);
        }
        return snapshot;
    }

    private static string TabSeparatedText(IReadOnlyList<IReadOnlyList<TableCell>> cells) =>
        string.Join("\r\n", cells.Select(row => string.Join("\t", row.Select(cell =>
            cell.Text.Replace("\t", " ").Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ").Replace("\v", " ")))));

    private static List<List<TableCell>>? ParseTabSeparatedCells(string text)
    {
        if (!text.Contains('\t')) return null;
        var lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0) return null;
        return lines.Select(line => line.Split('\t')
            .Select(cellText => new TableCell(cellText)).ToList()).ToList();
    }

    private TextBox? FocusedCellEditor()
    {
        if (Keyboard.FocusedElement is not TextBox focused) return null;
        foreach (var row in _editors)
            if (row.Contains(focused)) return focused;
        return null;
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

    // Equalize spacing keeps the total size: every row/column in the range
    // becomes the average of that range. Buttons use the selected range when
    // it spans at least two rows/columns and all rows/columns otherwise;
    // header double-clicks always use all rows/columns; divider
    // double-clicks use just the adjacent pair.
    private void EqualizeSelectedRows()
    {
        var first = 0; var last = _model.RowCount - 1;
        if (_hasRangeSelection)
        {
            var bounds = SelectedBounds;
            if (bounds.RowEnd > bounds.RowStart) { first = bounds.RowStart; last = bounds.RowEnd; }
        }
        EqualizeRows(first, last, first == 0 && last == _model.RowCount - 1 ? "all rows" : $"rows {first + 1}–{last + 1}");
    }

    private void EqualizeSelectedColumns()
    {
        var first = 0; var last = _model.ColumnCount - 1;
        if (_hasRangeSelection)
        {
            var bounds = SelectedBounds;
            if (bounds.ColumnEnd > bounds.ColumnStart) { first = bounds.ColumnStart; last = bounds.ColumnEnd; }
        }
        EqualizeColumns(first, last, first == 0 && last == _model.ColumnCount - 1 ? "all columns" : $"columns {ColumnLabel(first)}–{ColumnLabel(last)}");
    }

    private void EqualizeAllRowsAndColumns()
    {
        try
        {
            if (_model.RowCount < 2 && _model.ColumnCount < 2)
            {
                _status.Text = "Only one row and column — nothing to equalize. Add another row or column first.";
                return;
            }
            var hadSelection = _hasRangeSelection;
            var bounds = SelectedBounds;
            var selectedRow = _selectedRow; var selectedColumn = _selectedColumn;
            var rowAverage = _model.EqualizeAllRowHeights();
            _model.FixedRowHeights = true;
            var columnAverage = _model.EqualizeAllColumnWidths();
            Rebuild();
            RestoreSelection(hadSelection, bounds, selectedRow, selectedColumn);
            if (_model.RowCount < 2)
                _status.Text = $"Equalized all columns to {columnAverage:0.##} (total width unchanged).";
            else if (_model.ColumnCount < 2)
                _status.Text = $"Equalized all rows to {rowAverage:0.##} (total height unchanged).";
            else
                _status.Text = $"Equalized all rows to {rowAverage:0.##} and all columns to {columnAverage:0.##} (total size unchanged).";
        }
        catch (Exception ex) { _status.Text = "Spacing was not equalized: " + ex.Message; }
    }

    private void EqualizeRows(int firstRow, int lastRow, string description)
    {
        try
        {
            if (firstRow == lastRow)
            {
                _status.Text = "Only one row — nothing to equalize. Add another row first.";
                return;
            }
            var hadSelection = _hasRangeSelection;
            var bounds = SelectedBounds;
            var selectedRow = _selectedRow; var selectedColumn = _selectedColumn;
            var average = _model.EqualizeRowHeights(firstRow, lastRow);
            _model.FixedRowHeights = true;
            Rebuild();
            RestoreSelection(hadSelection, bounds, selectedRow, selectedColumn);
            _status.Text = $"Equalized {description} to {average:0.##} (total height unchanged).";
        }
        catch (Exception ex) { _status.Text = "Row heights were not equalized: " + ex.Message; }
    }

    private void EqualizeColumns(int firstColumn, int lastColumn, string description)
    {
        try
        {
            if (firstColumn == lastColumn)
            {
                _status.Text = "Only one column — nothing to equalize. Add another column first.";
                return;
            }
            var hadSelection = _hasRangeSelection;
            var bounds = SelectedBounds;
            var selectedRow = _selectedRow; var selectedColumn = _selectedColumn;
            var average = _model.EqualizeColumnWidths(firstColumn, lastColumn);
            Rebuild();
            RestoreSelection(hadSelection, bounds, selectedRow, selectedColumn);
            _status.Text = $"Equalized {description} to {average:0.##} (total width unchanged).";
        }
        catch (Exception ex) { _status.Text = "Column widths were not equalized: " + ex.Message; }
    }

    private void RestoreSelection(bool hadSelection,
        (int RowStart, int RowEnd, int ColumnStart, int ColumnEnd) bounds, int selectedRow, int selectedColumn)
    {
        if (hadSelection)
        {
            _rangeAnchorRow = Math.Clamp(bounds.RowStart, 0, _model.RowCount - 1);
            _rangeFocusRow = Math.Clamp(bounds.RowEnd, 0, _model.RowCount - 1);
            _rangeAnchorColumn = Math.Clamp(bounds.ColumnStart, 0, _model.ColumnCount - 1);
            _rangeFocusColumn = Math.Clamp(bounds.ColumnEnd, 0, _model.ColumnCount - 1);
            _hasRangeSelection = true;
            UpdateRangeSelection();
        }
        else
        {
            _selectedRow = Math.Clamp(selectedRow, 0, _model.RowCount - 1);
            _selectedColumn = Math.Clamp(selectedColumn, 0, _model.ColumnCount - 1);
            UpdateSelectionVisuals();
            UpdateStatus();
        }
    }

    // Fit to content measures each cell with its effective font (FormattedText,
    // like the 3D vector text) and sizes columns to the longest unwrapped
    // line, then rows to the wrapped height at those widths. Columns are
    // fitted before rows so row heights see the new widths. Fitting a range
    // considers every row for a column fit and every column for a row fit.
    private void FitSelectedRows()
    {
        var first = 0; var last = _model.RowCount - 1;
        if (_hasRangeSelection)
        {
            var bounds = SelectedBounds;
            first = bounds.RowStart; last = bounds.RowEnd;
        }
        FitRowsToContent(first, last, first == 0 && last == _model.RowCount - 1 ? "all rows" : $"rows {first + 1}–{last + 1}");
    }

    private void FitSelectedColumns()
    {
        var first = 0; var last = _model.ColumnCount - 1;
        if (_hasRangeSelection)
        {
            var bounds = SelectedBounds;
            first = bounds.ColumnStart; last = bounds.ColumnEnd;
        }
        FitColumnsToContent(first, last, first == 0 && last == _model.ColumnCount - 1 ? "all columns" : $"columns {ColumnLabel(first)}–{ColumnLabel(last)}");
    }

    private void FitAllToContent()
    {
        try
        {
            var hadSelection = _hasRangeSelection;
            var bounds = SelectedBounds;
            var selectedRow = _selectedRow; var selectedColumn = _selectedColumn;
            var widths = MeasureColumnWidths(0, _model.ColumnCount - 1);
            _model.FitColumnWidths(0, _model.ColumnCount - 1, widths);
            var heights = MeasureRowHeights(0, _model.RowCount - 1);
            _model.FitRowHeights(0, _model.RowCount - 1, heights);
            _model.FixedRowHeights = true;
            Rebuild();
            RestoreSelection(hadSelection, bounds, selectedRow, selectedColumn);
            _status.Text = "Fitted all rows and columns to content (longest line + padding, then wrapped text).";
        }
        catch (Exception ex) { _status.Text = "Fit to content failed: " + ex.Message; }
    }

    private void FitColumnsToContent(int firstColumn, int lastColumn, string description)
    {
        try
        {
            var hadSelection = _hasRangeSelection;
            var bounds = SelectedBounds;
            var selectedRow = _selectedRow; var selectedColumn = _selectedColumn;
            var widths = MeasureColumnWidths(firstColumn, lastColumn);
            _model.FitColumnWidths(firstColumn, lastColumn, widths);
            Rebuild();
            RestoreSelection(hadSelection, bounds, selectedRow, selectedColumn);
            _status.Text = $"Fitted {description} to content (longest line + padding).";
        }
        catch (Exception ex) { _status.Text = "Column fit failed: " + ex.Message; }
    }

    private void FitRowsToContent(int firstRow, int lastRow, string description)
    {
        try
        {
            var hadSelection = _hasRangeSelection;
            var bounds = SelectedBounds;
            var selectedRow = _selectedRow; var selectedColumn = _selectedColumn;
            var heights = MeasureRowHeights(firstRow, lastRow);
            _model.FitRowHeights(firstRow, lastRow, heights);
            _model.FixedRowHeights = true;
            Rebuild();
            RestoreSelection(hadSelection, bounds, selectedRow, selectedColumn);
            _status.Text = $"Fitted {description} to content (wrapped text + padding).";
        }
        catch (Exception ex) { _status.Text = "Row fit failed: " + ex.Message; }
    }

    private List<double> MeasureColumnWidths(int firstColumn, int lastColumn)
    {
        var scale = _model.ScaleFactor;
        var horizontalChrome = 14 * scale + 2;
        var result = new List<double>(lastColumn - firstColumn + 1);
        for (var column = firstColumn; column <= lastColumn; column++)
        {
            var requiredPixels = 0d;
            for (var row = 0; row < _model.RowCount; row++)
            {
                var cell = _model.Cell(row, column);
                var style = cell.GetEffectiveStyle();
                var lineWidth = MeasureLongestLineWidth(cell, style, style.FontSize * scale);
                requiredPixels = Math.Max(requiredPixels, lineWidth + horizontalChrome + FitBufferPixels);
            }
            result.Add(requiredPixels / scale);
        }
        return result;
    }

    private List<double> MeasureRowHeights(int firstRow, int lastRow)
    {
        var scale = _model.ScaleFactor;
        var horizontalChrome = 14 * scale + 2;
        var verticalChrome = 10 * scale + 2;
        var result = new List<double>(lastRow - firstRow + 1);
        for (var row = firstRow; row <= lastRow; row++)
        {
            var requiredPixels = 0d;
            for (var column = 0; column < _model.ColumnCount; column++)
            {
                var cell = _model.Cell(row, column);
                var style = cell.GetEffectiveStyle();
                var usable = Math.Max(1, _model.ColumnWidths[column] * scale - horizontalChrome - FitBufferPixels);
                var height = MeasureWrappedHeight(cell, style, style.FontSize * scale, usable);
                requiredPixels = Math.Max(requiredPixels, height + verticalChrome + FitBufferPixels);
            }
            result.Add(requiredPixels / scale);
        }
        return result;
    }

    private static Typeface FitTypeface(TableTextStyle style) => new(new FontFamily(style.FontFamily),
        style.Italic ? FontStyles.Italic : FontStyles.Normal,
        style.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);

    private static double MeasureLongestLineWidth(TableCell cell, TableTextStyle style, double fontSizePixels)
    {
        var typeface = FitTypeface(style);
        var longest = 0d;
        foreach (var paragraph in TableLayout.SplitParagraphs(cell.Text))
        {
            if (paragraph.Length == 0) continue;
            var formatted = new FormattedText(paragraph, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, fontSizePixels, Brushes.Black, 1d)
            {
                TextAlignment = TextAlignment.Left,
                LineHeight = fontSizePixels * 1.25
            };
            if (double.IsFinite(formatted.Width)) longest = Math.Max(longest, formatted.Width);
        }
        return longest;
    }

    private static double MeasureWrappedHeight(TableCell cell, TableTextStyle style, double fontSizePixels, double usableWidthPixels)
    {
        var value = TableLayout.NormalizeLineBreaks(cell.Text);
        if (value.Length == 0) return 0;
        var formatted = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            FitTypeface(style), fontSizePixels, Brushes.Black, 1d)
        {
            MaxTextWidth = Math.Max(1, usableWidthPixels),
            TextAlignment = Horizontal(cell.HorizontalAlignment),
            LineHeight = fontSizePixels * 1.25
        };
        return double.IsFinite(formatted.Height) ? Math.Max(0, formatted.Height) : fontSizePixels * 1.25;
    }

    private void CancelFitSequence() => _fitSequenceStep = 0;

    // Alt+H, then O, then I fits all rows and columns to content. Each step
    // must follow within FitSequenceTimeoutMs of the previous one (like
    // Tab-then-letter in the routing pad); any other key cancels and types
    // normally, so typing "hoi" in a cell never triggers Fit. Alt combos
    // report Key.System/SystemKey in WPF, so normalize before comparing.
    // Font pickers are excluded so typing a font name never arms the sequence.
    private bool HandleFitSequenceKey(KeyEventArgs e)
    {
        if (_rebuilding) return false;
        if (_fontFamily.IsKeyboardFocusWithin || _fontSize.IsKeyboardFocusWithin)
        {
            if (_fitSequenceStep != 0) { CancelFitSequence(); UpdateStatus(); }
            return false;
        }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var now = Environment.TickCount64;
        if (_fitSequenceStep == 0)
        {
            if (key == Key.H && (Keyboard.Modifiers & ModifierKeys.Alt) != 0 &&
                (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Windows)) == 0)
            {
                _fitSequenceStep = 1; _fitSequenceAt = now;
                _status.Text = "Fit: Alt+H pressed — press O then I within 1.2s to fit all rows and columns to content (Esc cancels).";
                return true;
            }
            return false;
        }
        if (now < _fitSequenceAt || now - _fitSequenceAt > FitSequenceTimeoutMs)
        {
            CancelFitSequence(); UpdateStatus(); return false;
        }
        if (key == Key.Escape)
        {
            CancelFitSequence(); UpdateStatus(); return true;
        }
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Windows)) != 0)
        {
            CancelFitSequence(); UpdateStatus(); return false;
        }
        if (_fitSequenceStep == 1 && key == Key.O)
        {
            _fitSequenceStep = 2; _fitSequenceAt = now;
            _status.Text = "Fit: Alt+H, O pressed — press I to fit all rows and columns to content (Esc cancels).";
            return true;
        }
        if (_fitSequenceStep == 2 && key == Key.I)
        {
            CancelFitSequence();
            FitAllToContent();
            return true;
        }
        CancelFitSequence(); UpdateStatus(); return false;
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
                Bold = _bold.IsChecked == true, Italic = _italic.IsChecked == true,
                FontSize = ParseFontSize(_fontSize.Text)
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

    private void ApplyEditorStyle(TextBox editor, TableTextStyle style)
    {
        editor.Foreground = TextBrush(style.Color);
        editor.FontFamily = new FontFamily(style.FontFamily);
        editor.FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
        editor.FontStyle = style.Italic ? FontStyles.Italic : FontStyles.Normal;
        editor.FontSize = style.FontSize * _model.ScaleFactor;
    }

    private static string FormatFontSize(double size) =>
        size.ToString("0.##", CultureInfo.InvariantCulture);

    private static double ParseFontSize(string text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var size) &&
            !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out size))
            throw new ArgumentException(
                $"\"{text}\" is not a font size. Enter a number between {TableTextStyle.MinFontSize:0} and {TableTextStyle.MaxFontSize:0}.");
        return size;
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
            _fontSize.Text = FormatFontSize(style.FontSize);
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
