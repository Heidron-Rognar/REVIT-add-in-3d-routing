using System.Text.Json;

namespace SmoothRoute;

// These DTOs deliberately contain no Revit or WPF types. The same payload can be
// validated by the Revit-free tests and stored as one extensible-storage string.
public sealed class TablePointData
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
}

public sealed class TableTextStyleData
{
    public string FontFamily { get; set; } = TableTextStyle.DefaultFontFamily;
    public int Color { get; set; } = TableTextStyle.DefaultColor;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    // Additive in the version-2 payload: older saved tables have no such
    // field and deserialize to the historical editor default above.
    public double FontSize { get; set; } = TableTextStyle.DefaultFontSize;
    public bool IsLegacyDefault { get; set; }
}

public sealed class TableCellData
{
    public string Text { get; set; } = "";
    public int Horizontal { get; set; } = (int)TableHorizontalAlignment.Left;
    public int Vertical { get; set; } = (int)TableVerticalAlignment.Center;
    // Optional in version 2: an omitted style means no per-cell override. The
    // deserializer explicitly materializes defaults when migrating a version-1
    // payload, so older tables do not silently acquire a different implicit style.
    public TableTextStyleData? Style { get; set; }
}

public sealed class TableModelData
{
    public double ScaleFactor { get; set; } = 1.0;
    public bool FixedRowHeights { get; set; }
    public List<double> ColumnWidths { get; set; } = new();
    public List<double> RowHeights { get; set; } = new();
    public List<List<TableCellData>> Rows { get; set; } = new();
}

public sealed class TableRecord
{
    public const int CurrentVersion = 2;
    public const int LegacyVersion = 1;
    public int Version { get; set; } = CurrentVersion;
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "Model";
    public string ViewId { get; set; } = "";
    public string ViewUniqueId { get; set; } = "";
    public TableModelData Table { get; set; } = new();
    public TablePointData Origin { get; set; } = new();
    public TablePointData BoundsMin { get; set; } = new();
    public TablePointData BoundsMax { get; set; } = new();
    public string AnchorElementId { get; set; } = "";
    public string AnchorUniqueId { get; set; } = "";
    public TablePointData AnchorLocal { get; set; } = new();
    public TablePointData AnchorDirection { get; set; } = new();
    public TablePointData? RightDirection { get; set; }
    public TablePointData? UpDirection { get; set; }
    public double? ViewScale { get; set; }
}

public static class TableSerialization
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static TableModelData Snapshot(TableModel model)
    {
        if (model is null) throw new ArgumentNullException(nameof(model));
        model.Validate();
        var snapshot = new TableModelData
        {
            ScaleFactor = model.ScaleFactor,
            FixedRowHeights = model.FixedRowHeights,
            ColumnWidths = model.ColumnWidths.ToList(),
            RowHeights = model.RowHeights.ToList()
        };
        for (var row = 0; row < model.RowCount; row++)
        {
            var cells = new List<TableCellData>(model.ColumnCount);
            for (var column = 0; column < model.ColumnCount; column++)
            {
                var cell = model.Cell(row, column);
                cells.Add(new TableCellData
                {
                    Text = cell.Text,
                    Horizontal = (int)cell.HorizontalAlignment,
                    Vertical = (int)cell.VerticalAlignment,
                    Style = cell.Style is { } style ? new TableTextStyleData
                    {
                        FontFamily = style.FontFamily, Color = style.Color, Bold = style.Bold, Italic = style.Italic,
                        FontSize = style.FontSize, IsLegacyDefault = style.IsLegacyDefault
                    } : null
                });
            }
            snapshot.Rows.Add(cells);
        }
        return snapshot;
    }

    public static TableModel Restore(TableModelData? data)
    {
        if (data is null) throw new ArgumentException("The saved table has no model data.", nameof(data));
        if (data.ColumnWidths is null || data.RowHeights is null || data.Rows is null ||
            data.Rows.Count == 0 || data.ColumnWidths.Count == 0 || data.RowHeights.Count != data.Rows.Count)
            throw new ArgumentException("The saved table structure is inconsistent.", nameof(data));
        var columns = data.ColumnWidths.Count;
        if (data.Rows.Any(row => row is null || row.Count != columns))
            throw new ArgumentException("The saved table rows have inconsistent column counts.", nameof(data));
        var model = TableModel.Create(data.Rows.Count, columns);
        model.ScaleFactor = data.ScaleFactor;
        model.FixedRowHeights = data.FixedRowHeights;
        for (var column = 0; column < columns; column++)
        {
            var width = data.ColumnWidths[column];
            if (!IsSize(width, TableModel.MinColumnWidth, TableModel.MaxColumnWidth))
                throw new ArgumentException("The saved table contains an invalid column width.", nameof(data));
            model.ResizeColumn(column, width);
        }
        for (var row = 0; row < data.Rows.Count; row++)
        {
            var height = data.RowHeights[row];
            if (!IsSize(height, TableModel.MinRowHeight, TableModel.MaxRowHeight))
                throw new ArgumentException("The saved table contains an invalid row height.", nameof(data));
            model.ResizeRow(row, height);
            for (var column = 0; column < columns; column++)
            {
                var cell = data.Rows[row][column] ?? throw new ArgumentException("A saved table cell is missing.", nameof(data));
                if (!Enum.IsDefined((TableHorizontalAlignment)cell.Horizontal) || !Enum.IsDefined((TableVerticalAlignment)cell.Vertical))
                    throw new ArgumentException("The saved table contains an invalid alignment.", nameof(data));
                model.SetText(row, column, cell.Text);
                model.SetAlignment(row, column, (TableHorizontalAlignment)cell.Horizontal, (TableVerticalAlignment)cell.Vertical);
                model.SetStyle(row, column, cell.Style is { } style ? new TableTextStyle
                {
                    FontFamily = style.FontFamily, Color = style.Color, Bold = style.Bold, Italic = style.Italic,
                    FontSize = style.FontSize, IsLegacyDefault = style.IsLegacyDefault
                } : null);
            }
        }
        model.Validate();
        return model;
    }

    public static string Serialize(TableRecord record)
    {
        if (record is null) throw new ArgumentNullException(nameof(record));
        ValidateRecord(record);
        return JsonSerializer.Serialize(record, Options);
    }

    public static TableRecord Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("The saved table payload is empty.", nameof(json));
        TableRecord? record;
        try { record = JsonSerializer.Deserialize<TableRecord>(json, Options); }
        catch (JsonException ex) { throw new ArgumentException("The saved table payload is not valid JSON.", nameof(json), ex); }
        if (record is null) throw new ArgumentException("The saved table payload is invalid.", nameof(json));
        if (record.Version == TableRecord.LegacyVersion)
        {
            MigrateLegacyStyles(record);
            record.Version = TableRecord.CurrentVersion;
        }
        ValidateRecord(record);
        return record;
    }

    private static void MigrateLegacyStyles(TableRecord record)
    {
        // Version 1 predates cell styles. Make the old editor/vector-text defaults
        // explicit instead of leaving a null that could later mean project default.
        // A null cell is left for the structural validator to report.
        if (record.Table?.Rows is null) return;
        foreach (var row in record.Table.Rows)
        {
            if (row is null) continue;
            foreach (var cell in row)
                if (cell is not null && cell.Style is null)
                    cell.Style = new TableTextStyleData { IsLegacyDefault = true };
        }
    }

    private static void ValidateRecord(TableRecord record)
    {
        if (record.Version != TableRecord.CurrentVersion)
            throw new InvalidOperationException($"Unsupported table data version {record.Version}.");
        if (string.IsNullOrWhiteSpace(record.Id)) throw new ArgumentException("The saved table has no identifier.");
        if (record.Kind is not ("Model" or "Annotation")) throw new ArgumentException("The saved table representation is unknown.");
        if (string.IsNullOrWhiteSpace(record.ViewId) && string.IsNullOrWhiteSpace(record.ViewUniqueId))
            throw new ArgumentException("The saved table has no owner view.");
        if (record.Origin is null || record.BoundsMin is null || record.BoundsMax is null || record.AnchorLocal is null || record.AnchorDirection is null)
            throw new ArgumentException("The saved table has incomplete placement data.");
        ValidatePoint(record.Origin, "origin"); ValidatePoint(record.BoundsMin, "minimum bounds");
        ValidatePoint(record.BoundsMax, "maximum bounds"); ValidatePoint(record.AnchorLocal, "anchor offset");
        ValidatePoint(record.AnchorDirection, "anchor direction");
        if (record.RightDirection is { } right) ValidatePoint(right, "right direction");
        if (record.UpDirection is { } up) ValidatePoint(up, "up direction");
        if (record.ViewScale is { } scale && (!double.IsFinite(scale) || scale <= 0))
            throw new ArgumentException("The saved table has an invalid view scale.");
        if (record.Kind == "Annotation" && string.IsNullOrWhiteSpace(record.AnchorElementId) && string.IsNullOrWhiteSpace(record.AnchorUniqueId))
            throw new ArgumentException("The saved annotation table has no draggable grid anchor.");
        _ = Restore(record.Table);
    }

    private static bool IsSize(double value, double minimum, double maximum) =>
        double.IsFinite(value) && value >= minimum && value <= maximum;

    private static void ValidatePoint(TablePointData point, string description)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z))
            throw new ArgumentException($"The saved table has an invalid {description}.");
    }
}
