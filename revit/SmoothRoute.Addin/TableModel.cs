using System.Globalization;

namespace SmoothRoute;

public enum TableHorizontalAlignment { Left, Center, Right, Justify }
public enum TableVerticalAlignment { Top, Center, Bottom }

// Text styling is kept independent of WPF and Revit. Color uses the familiar
// 0xRRGGBB representation; Revit's packed color conversion is explicit below.
// A null style on a TableCell means "use the existing project/table default".
public sealed class TableTextStyle
{
    public const string DefaultFontFamily = "Segoe UI";
    public const int DefaultColor = 0x000000;
    public const int MaxFontFamilyLength = 256;
    // Editor points at 100% whole-table scale. The default preserves the
    // historical fixed editor size, so tables saved before per-cell font
    // sizes existed render exactly as before.
    public const double DefaultFontSize = 14;
    public const double MinFontSize = 6;
    public const double MaxFontSize = 72;

    public string FontFamily { get; set; } = DefaultFontFamily;
    public int Color { get; set; } = DefaultColor;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public double FontSize { get; set; } = DefaultFontSize;
    // True only for the explicit defaults materialized while migrating a
    // version-1 payload. It preserves the old native representation until the
    // user chooses a new style; it is not a general style override flag.
    public bool IsLegacyDefault { get; set; }

    public int Red => (Color >> 16) & 0xff;
    public int Green => (Color >> 8) & 0xff;
    public int Blue => Color & 0xff;

    public TableTextStyle Clone() => new()
    {
        FontFamily = FontFamily, Color = Color, Bold = Bold, Italic = Italic, FontSize = FontSize, IsLegacyDefault = IsLegacyDefault
    };

    // A stable, delimiter-safe key lets the annotation builder reuse a duplicated
    // TextNoteType without putting an arbitrary font name in a Revit type name.
    public string CacheKey => FontFamily + "\u001f" + Color + "\u001f" + (Bold ? "1" : "0") + "\u001f" + (Italic ? "1" : "0") + "\u001f" + FontSize.ToString("0.###", CultureInfo.InvariantCulture) + "\u001f" + (IsLegacyDefault ? "L" : "C");

    public int ToRevitColorParameterValue() => Red + (Green << 8) + (Blue << 16);

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(FontFamily))
            throw new ArgumentException("A table cell font family cannot be empty.", nameof(FontFamily));
        if (FontFamily.Length > MaxFontFamilyLength || FontFamily.Any(char.IsControl))
            throw new ArgumentException("A table cell font family is not valid.", nameof(FontFamily));
        if (Color < 0 || Color > 0xffffff)
            throw new ArgumentException("A table cell color must be a 24-bit RGB value.", nameof(Color));
        if (!double.IsFinite(FontSize) || FontSize < MinFontSize || FontSize > MaxFontSize)
            throw new ArgumentException($"A table cell font size must be between {MinFontSize:0} and {MaxFontSize:0}.", nameof(FontSize));
        if (IsLegacyDefault && (FontFamily != DefaultFontFamily || Color != DefaultColor || Bold || Italic || FontSize != DefaultFontSize))
            throw new ArgumentException("Legacy default styles must retain the original default font and color.", nameof(IsLegacyDefault));
    }
}

// One-click colors for the cell text color picker, in the same 0xRRGGBB
// representation as TableTextStyle.Color. These are the familiar standard
// web colors, ordered light-to-dark within each hue family so the palette
// reads as a grid; exact RGB entry remains available for anything else.
public readonly record struct TableColorPreset(string Name, int Rgb)
{
    public int Red => (Rgb >> 16) & 0xff;
    public int Green => (Rgb >> 8) & 0xff;
    public int Blue => Rgb & 0xff;
    public string Hex => $"#{Rgb:X6}";
}

public static class TableColorPresets
{
    public static IReadOnlyList<TableColorPreset> All { get; } = Array.AsReadOnly(new[]
    {
        new TableColorPreset("Black", 0x000000),
        new TableColorPreset("White", 0xffffff),
        new TableColorPreset("Light gray", 0xc0c0c0),
        new TableColorPreset("Gray", 0x808080),
        new TableColorPreset("Maroon", 0x800000),
        new TableColorPreset("Red", 0xff0000),
        new TableColorPreset("Orange", 0xffa500),
        new TableColorPreset("Yellow", 0xffff00),
        new TableColorPreset("Lime", 0x00ff00),
        new TableColorPreset("Green", 0x008000),
        new TableColorPreset("Teal", 0x008080),
        new TableColorPreset("Cyan", 0x00ffff),
        new TableColorPreset("Blue", 0x0000ff),
        new TableColorPreset("Navy", 0x000080),
        new TableColorPreset("Purple", 0x800080),
        new TableColorPreset("Magenta", 0xff00ff)
    });

    public static TableColorPreset? Find(int rgb)
    {
        foreach (var preset in All)
            if (preset.Rgb == rgb) return preset;
        return null;
    }
}

// A cell is deliberately independent of WPF and Revit. The editor and the native
// builder share the same values, so alignment, styling and resizing survive the round trip.
public sealed class TableCell
{
    public string Text { get; set; } = "";
    public TableHorizontalAlignment HorizontalAlignment { get; set; } = TableHorizontalAlignment.Left;
    public TableVerticalAlignment VerticalAlignment { get; set; } = TableVerticalAlignment.Center;
    public TableTextStyle? Style { get; set; }

    public TableCell() { }
    public TableCell(string text, TableHorizontalAlignment horizontal = TableHorizontalAlignment.Left,
        TableVerticalAlignment vertical = TableVerticalAlignment.Center, TableTextStyle? style = null)
    {
        Text = text ?? "";
        HorizontalAlignment = horizontal;
        VerticalAlignment = vertical;
        Style = style?.Clone();
    }
    public TableTextStyle GetEffectiveStyle() => Style?.Clone() ?? new TableTextStyle();
    public TableCell Clone() => new(Text, HorizontalAlignment, VerticalAlignment, Style);
}

public sealed class TableModel
{
    public const int DefaultRows = 3;
    public const int DefaultColumns = 3;
    public const int MaxRows = 100;
    public const int MaxColumns = 20;
    public const int MaxCells = 2000;
    public const int MaxCellTextLength = 2000;
    public const double DefaultColumnWidth = 160;
    public const double DefaultRowHeight = 56;
    public const double MinColumnWidth = 24;
    public const double MaxColumnWidth = 2400;
    public const double MinRowHeight = 16;
    public const double MaxRowHeight = 1000;
    public const double MinScaleFactor = 0.5;
    public const double MaxScaleFactor = 2.0;

    private double _scaleFactor = 1.0;
    private readonly List<List<TableCell>> _rows = new();
    private readonly List<double> _columnWidths = new();
    private readonly List<double> _rowHeights = new();

    private TableModel() { }

    public int RowCount => _rows.Count;
    public int ColumnCount => _rows[0].Count;
    public int CellCount => RowCount * ColumnCount;
    public IReadOnlyList<double> ColumnWidths => _columnWidths;
    public IReadOnlyList<double> RowHeights => _rowHeights;
    // Normally native layout grows a row when wrapped content needs more room.
    // Set this after a user manually resizes rows to honor those sizes exactly.
    public bool FixedRowHeights { get; set; }
    public double ScaleFactor
    {
        get => _scaleFactor;
        set
        {
            if (!double.IsFinite(value) || value < MinScaleFactor || value > MaxScaleFactor)
                throw new ArgumentOutOfRangeException(nameof(value), $"Table scale must be between {MinScaleFactor:P0} and {MaxScaleFactor:P0}.");
            _scaleFactor = value;
        }
    }
    public IReadOnlyList<TableCell> this[int row] => _rows[row];
    public TableCell Cell(int row, int column) => _rows[row][column];

    public static TableModel Create(int rows, int columns)
    {
        ValidateDimensions(rows, columns);
        var model = new TableModel();
        for (var column = 0; column < columns; column++) model._columnWidths.Add(DefaultColumnWidth);
        for (var row = 0; row < rows; row++)
        {
            model._rowHeights.Add(DefaultRowHeight);
            var cells = new List<TableCell>(columns);
            for (var column = 0; column < columns; column++) cells.Add(new TableCell());
            model._rows.Add(cells);
        }
        return model;
    }

    public static void ValidateDimensions(int rows, int columns)
    {
        if (rows < 1 || rows > MaxRows) throw new ArgumentException($"Rows must be between 1 and {MaxRows}.", nameof(rows));
        if (columns < 1 || columns > MaxColumns) throw new ArgumentException($"Columns must be between 1 and {MaxColumns}.", nameof(columns));
        ValidateCapacity(rows, columns);
    }

    private static void ValidateCapacity(int rows, int columns)
    {
        if ((long)rows * columns > MaxCells)
            throw new ArgumentException($"A table can contain at most {MaxCells} cells. Use fewer rows or columns.");
    }

    public void AddRow(int? index = null)
    {
        var at = index ?? RowCount;
        if (at < 0 || at > RowCount) throw new ArgumentOutOfRangeException(nameof(index));
        if (RowCount >= MaxRows) throw new InvalidOperationException($"A table can contain at most {MaxRows} rows.");
        ValidateCapacity(RowCount + 1, ColumnCount);
        _rows.Insert(at, Enumerable.Range(0, ColumnCount).Select(_ => new TableCell()).ToList());
        _rowHeights.Insert(at, DefaultRowHeight);
    }

    public void AddColumn(int? index = null)
    {
        var at = index ?? ColumnCount;
        if (at < 0 || at > ColumnCount) throw new ArgumentOutOfRangeException(nameof(index));
        if (ColumnCount >= MaxColumns) throw new InvalidOperationException($"A table can contain at most {MaxColumns} columns.");
        ValidateCapacity(RowCount, ColumnCount + 1);
        foreach (var row in _rows) row.Insert(at, new TableCell());
        _columnWidths.Insert(at, DefaultColumnWidth);
    }

    public void RemoveRow(int index)
    {
        if (RowCount <= 1) throw new InvalidOperationException("A table needs at least one row.");
        if (index < 0 || index >= RowCount) throw new ArgumentOutOfRangeException(nameof(index));
        _rows.RemoveAt(index); _rowHeights.RemoveAt(index);
    }

    public void RemoveColumn(int index)
    {
        if (ColumnCount <= 1) throw new InvalidOperationException("A table needs at least one column.");
        if (index < 0 || index >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(index));
        foreach (var row in _rows) row.RemoveAt(index);
        _columnWidths.RemoveAt(index);
    }

    public void MoveRow(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= RowCount) throw new ArgumentOutOfRangeException(nameof(fromIndex));
        if (toIndex < 0 || toIndex >= RowCount) throw new ArgumentOutOfRangeException(nameof(toIndex));
        if (fromIndex == toIndex) return;
        var row = _rows[fromIndex]; var height = _rowHeights[fromIndex];
        _rows.RemoveAt(fromIndex); _rowHeights.RemoveAt(fromIndex);
        _rows.Insert(toIndex, row); _rowHeights.Insert(toIndex, height);
    }

    public void MoveColumn(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(fromIndex));
        if (toIndex < 0 || toIndex >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(toIndex));
        if (fromIndex == toIndex) return;
        var width = _columnWidths[fromIndex];
        _columnWidths.RemoveAt(fromIndex); _columnWidths.Insert(toIndex, width);
        foreach (var row in _rows)
        {
            var cell = row[fromIndex]; row.RemoveAt(fromIndex); row.Insert(toIndex, cell);
        }
    }

    public void ResizeColumn(int index, double width)
    {
        if (index < 0 || index >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(index));
        if (!double.IsFinite(width)) throw new ArgumentException("Column width must be finite.", nameof(width));
        _columnWidths[index] = Math.Clamp(width, MinColumnWidth, MaxColumnWidth);
    }

    public void ResizeRow(int index, double height)
    {
        if (index < 0 || index >= RowCount) throw new ArgumentOutOfRangeException(nameof(index));
        if (!double.IsFinite(height)) throw new ArgumentException("Row height must be finite.", nameof(height));
        _rowHeights[index] = Math.Clamp(height, MinRowHeight, MaxRowHeight);
    }

    // Equalize spacing: set every column in the inclusive range to the
    // average width of that range, preserving the total width. A single
    // column is left unchanged. Returns the applied (average) width.
    public double EqualizeColumnWidths(int firstColumn, int lastColumn)
    {
        if (firstColumn < 0 || firstColumn >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(firstColumn));
        if (lastColumn < 0 || lastColumn >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(lastColumn));
        if (firstColumn > lastColumn) throw new ArgumentOutOfRangeException(nameof(firstColumn), "The first column must not come after the last column.");
        var count = lastColumn - firstColumn + 1;
        if (count == 1) return _columnWidths[firstColumn];
        var total = 0d;
        for (var column = firstColumn; column <= lastColumn; column++) total += _columnWidths[column];
        var average = Math.Clamp(total / count, MinColumnWidth, MaxColumnWidth);
        for (var column = firstColumn; column <= lastColumn; column++) _columnWidths[column] = average;
        return average;
    }

    // Equalize spacing: set every row in the inclusive range to the average
    // height of that range, preserving the total height. A single row is
    // left unchanged. Returns the applied (average) height.
    public double EqualizeRowHeights(int firstRow, int lastRow)
    {
        if (firstRow < 0 || firstRow >= RowCount) throw new ArgumentOutOfRangeException(nameof(firstRow));
        if (lastRow < 0 || lastRow >= RowCount) throw new ArgumentOutOfRangeException(nameof(lastRow));
        if (firstRow > lastRow) throw new ArgumentOutOfRangeException(nameof(firstRow), "The first row must not come after the last row.");
        var count = lastRow - firstRow + 1;
        if (count == 1) return _rowHeights[firstRow];
        var total = 0d;
        for (var row = firstRow; row <= lastRow; row++) total += _rowHeights[row];
        var average = Math.Clamp(total / count, MinRowHeight, MaxRowHeight);
        for (var row = firstRow; row <= lastRow; row++) _rowHeights[row] = average;
        return average;
    }

    public double EqualizeAllColumnWidths() => EqualizeColumnWidths(0, ColumnCount - 1);

    public double EqualizeAllRowHeights() => EqualizeRowHeights(0, RowCount - 1);

    // Fit to content: set every column in the inclusive range to the
    // measured required width (model units, already including padding).
    // Values are clamped to the allowed range; non-finite values are
    // rejected like ResizeColumn/ResizeRow.
    public void FitColumnWidths(int firstColumn, int lastColumn, IReadOnlyList<double> requiredWidths)
    {
        if (firstColumn < 0 || firstColumn >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(firstColumn));
        if (lastColumn < 0 || lastColumn >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(lastColumn));
        if (firstColumn > lastColumn) throw new ArgumentOutOfRangeException(nameof(firstColumn), "The first column must not come after the last column.");
        if (requiredWidths is null) throw new ArgumentNullException(nameof(requiredWidths));
        if (requiredWidths.Count != lastColumn - firstColumn + 1)
            throw new ArgumentException("The fitted widths must match the column range.", nameof(requiredWidths));
        for (var index = 0; index < requiredWidths.Count; index++)
        {
            var width = requiredWidths[index];
            if (!double.IsFinite(width)) throw new ArgumentException("Fitted column width must be finite.", nameof(requiredWidths));
            _columnWidths[firstColumn + index] = Math.Clamp(width, MinColumnWidth, MaxColumnWidth);
        }
    }

    // Fit to content: set every row in the inclusive range to the measured
    // required height (model units, already including padding).
    public void FitRowHeights(int firstRow, int lastRow, IReadOnlyList<double> requiredHeights)
    {
        if (firstRow < 0 || firstRow >= RowCount) throw new ArgumentOutOfRangeException(nameof(firstRow));
        if (lastRow < 0 || lastRow >= RowCount) throw new ArgumentOutOfRangeException(nameof(lastRow));
        if (firstRow > lastRow) throw new ArgumentOutOfRangeException(nameof(firstRow), "The first row must not come after the last row.");
        if (requiredHeights is null) throw new ArgumentNullException(nameof(requiredHeights));
        if (requiredHeights.Count != lastRow - firstRow + 1)
            throw new ArgumentException("The fitted heights must match the row range.", nameof(requiredHeights));
        for (var index = 0; index < requiredHeights.Count; index++)
        {
            var height = requiredHeights[index];
            if (!double.IsFinite(height)) throw new ArgumentException("Fitted row height must be finite.", nameof(requiredHeights));
            _rowHeights[firstRow + index] = Math.Clamp(height, MinRowHeight, MaxRowHeight);
        }
    }

    public void SetText(int row, int column, string? text)
    {
        var value = text ?? "";
        if (value.Length > MaxCellTextLength)
            throw new ArgumentException($"A cell can contain at most {MaxCellTextLength} characters.", nameof(text));
        Cell(row, column).Text = value;
    }

    public void SetAlignment(int row, int column, TableHorizontalAlignment horizontal, TableVerticalAlignment vertical)
    {
        if (!Enum.IsDefined(horizontal)) throw new ArgumentOutOfRangeException(nameof(horizontal));
        if (!Enum.IsDefined(vertical)) throw new ArgumentOutOfRangeException(nameof(vertical));
        var cell = Cell(row, column); cell.HorizontalAlignment = horizontal; cell.VerticalAlignment = vertical;
    }

    public void SetStyle(int row, int column, TableTextStyle? style)
    {
        style?.Validate();
        Cell(row, column).Style = style?.Clone();
    }

    public void CopyCellToRow(int sourceRow, int sourceColumn)
    {
        var source = Cell(sourceRow, sourceColumn).Clone();
        for (var column = 0; column < ColumnCount; column++)
            _rows[sourceRow][column] = source.Clone();
    }

    public void CopyCellToColumn(int sourceRow, int sourceColumn)
    {
        var source = Cell(sourceRow, sourceColumn).Clone();
        for (var row = 0; row < RowCount; row++)
            _rows[row][sourceColumn] = source.Clone();
    }

    // Excel-style fill: tile a snapshot of the source block over the target
    // block, like dragging the fill handle in a spreadsheet. Cells inside
    // the source block are left untouched, the pattern is anchored at the
    // source's top-left corner (so filling up/left continues the pattern
    // backwards), and every written cell is an independent clone. Returns
    // how many cells outside the source were filled.
    public int FillCells(int sourceRow, int sourceColumn, int sourceRows, int sourceColumns,
        int targetRow, int targetColumn, int targetRows, int targetColumns)
    {
        ValidateBlock(sourceRow, sourceColumn, sourceRows, sourceColumns, nameof(sourceRow), nameof(sourceColumn), nameof(sourceRows), nameof(sourceColumns));
        ValidateBlock(targetRow, targetColumn, targetRows, targetColumns, nameof(targetRow), nameof(targetColumn), nameof(targetRows), nameof(targetColumns));
        var pattern = SnapshotCells(sourceRow, sourceColumn, sourceRows, sourceColumns);
        var changed = 0;
        for (var row = targetRow; row < targetRow + targetRows; row++)
        {
            for (var column = targetColumn; column < targetColumn + targetColumns; column++)
            {
                if (row >= sourceRow && row < sourceRow + sourceRows &&
                    column >= sourceColumn && column < sourceColumn + sourceColumns) continue;
                _rows[row][column] = pattern[PositiveMod(row - sourceRow, sourceRows)][PositiveMod(column - sourceColumn, sourceColumns)].Clone();
                changed++;
            }
        }
        return changed;
    }

    // Paste a rectangular pattern (a clipboard snapshot, not necessarily
    // cells from this table) tiled over the target block. The pattern is
    // cloned first, so later edits to the caller's cells cannot affect the
    // table (and vice versa). Returns how many cells were pasted; callers
    // clip the target to the table edge when a paste would overflow.
    public int PasteCells(IReadOnlyList<IReadOnlyList<TableCell>> pattern,
        int targetRow, int targetColumn, int targetRows, int targetColumns)
    {
        if (pattern is null) throw new ArgumentNullException(nameof(pattern));
        if (pattern.Count == 0) throw new ArgumentException("The pasted block needs at least one row.", nameof(pattern));
        var patternColumns = pattern[0]?.Count ?? 0;
        if (patternColumns == 0) throw new ArgumentException("The pasted block needs at least one column.", nameof(pattern));
        var snapshot = new List<List<TableCell>>(pattern.Count);
        foreach (var patternRow in pattern)
        {
            if (patternRow is null || patternRow.Count != patternColumns || patternRow.Any(cell => cell is null))
                throw new ArgumentException("The pasted block must be rectangular with no empty cells.", nameof(pattern));
            snapshot.Add(patternRow.Select(cell => cell.Clone()).ToList());
        }
        ValidateBlock(targetRow, targetColumn, targetRows, targetColumns, nameof(targetRow), nameof(targetColumn), nameof(targetRows), nameof(targetColumns));
        for (var row = 0; row < targetRows; row++)
            for (var column = 0; column < targetColumns; column++)
                _rows[targetRow + row][targetColumn + column] =
                    snapshot[row % snapshot.Count][column % patternColumns].Clone();
        return targetRows * targetColumns;
    }

    private void ValidateBlock(int row, int column, int rows, int columns,
        string rowName, string columnName, string rowsName, string columnsName)
    {
        if (rows < 1) throw new ArgumentOutOfRangeException(rowsName, "A block needs at least one row.");
        if (columns < 1) throw new ArgumentOutOfRangeException(columnsName, "A block needs at least one column.");
        if (row < 0 || row > RowCount - rows) throw new ArgumentOutOfRangeException(rowName, "The block starts outside the table.");
        if (column < 0 || column > ColumnCount - columns) throw new ArgumentOutOfRangeException(columnName, "The block starts outside the table.");
    }

    private List<List<TableCell>> SnapshotCells(int row, int column, int rows, int columns)
    {
        var snapshot = new List<List<TableCell>>(rows);
        for (var r = 0; r < rows; r++)
        {
            var snapshotRow = new List<TableCell>(columns);
            for (var c = 0; c < columns; c++) snapshotRow.Add(_rows[row + r][column + c].Clone());
            snapshot.Add(snapshotRow);
        }
        return snapshot;
    }

    private static int PositiveMod(int value, int count) => ((value % count) + count) % count;

    public void Validate()
    {
        ValidateDimensions(RowCount, ColumnCount);
        if (!double.IsFinite(ScaleFactor) || ScaleFactor < MinScaleFactor || ScaleFactor > MaxScaleFactor)
            throw new InvalidOperationException("The table scale is invalid.");
        if (_columnWidths.Count != ColumnCount || _rowHeights.Count != RowCount || _rows.Any(row => row.Count != ColumnCount))
            throw new InvalidOperationException("The table structure is inconsistent.");
        if (_columnWidths.Any(width => !double.IsFinite(width) || width < MinColumnWidth || width > MaxColumnWidth) ||
            _rowHeights.Any(height => !double.IsFinite(height) || height < MinRowHeight || height > MaxRowHeight))
            throw new InvalidOperationException("A table row or column has an invalid size.");
        foreach (var row in _rows)
            foreach (var cell in row)
            {
                if (cell.Text.Length > MaxCellTextLength) throw new InvalidOperationException("A table cell is too long.");
                if (!Enum.IsDefined(cell.HorizontalAlignment) || !Enum.IsDefined(cell.VerticalAlignment))
                    throw new InvalidOperationException("A table cell has an invalid alignment.");
                cell.Style?.Validate();
            }
    }

    public TableModel Clone()
    {
        var copy = Create(RowCount, ColumnCount);
        copy.ScaleFactor = ScaleFactor;
        copy.FixedRowHeights = FixedRowHeights;
        for (var column = 0; column < ColumnCount; column++) copy._columnWidths[column] = _columnWidths[column];
        for (var row = 0; row < RowCount; row++)
        {
            copy._rowHeights[row] = _rowHeights[row];
            for (var column = 0; column < ColumnCount; column++) copy._rows[row][column] = _rows[row][column].Clone();
        }
        return copy;
    }
}
