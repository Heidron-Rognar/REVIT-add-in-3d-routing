using System.Globalization;
using Autodesk.Revit.DB;

namespace SmoothRoute;

internal sealed record TableBuildResult(long ElementId, string TableId, string Kind,
    int Rows, int Columns, int TextElementCount);

internal sealed class TableFrame
{
    public TableFrame(View view, XYZ origin, bool modelSpace, TableRecord? record = null)
    {
        View = view ?? throw new ArgumentNullException(nameof(view));
        Origin = origin ?? throw new ArgumentNullException(nameof(origin));
        Right = record?.RightDirection is { } savedRight
            ? TableNative.Direction(savedRight, "right")
            : view.RightDirection?.Normalize() ?? throw new InvalidOperationException("The view has no right direction.");
        Up = record?.UpDirection is { } savedUp
            ? TableNative.Direction(savedUp, "up")
            : view.UpDirection?.Normalize() ?? throw new InvalidOperationException("The view has no up direction.");
        if (Right.IsZeroLength() || Up.IsZeroLength()) throw new InvalidOperationException("The view directions are invalid.");
        ModelSpace = modelSpace;
        var scale = modelSpace ? (record?.ViewScale ?? view.Scale) : 1;
        if (!double.IsFinite(scale) || scale <= 0)
            throw new InvalidOperationException("Open an orthographic view with a usable scale.");
        Scale = scale;
        FeetPerEditorUnit = TableNative.PixelsToPaperFeet(1) * scale;
    }
    public View View { get; }
    public XYZ Origin { get; }
    public XYZ Right { get; }
    public XYZ Up { get; }
    public bool ModelSpace { get; }
    public double Scale { get; }
    public double FeetPerEditorUnit { get; }
    public XYZ Point(double x, double y) => TableNative.CheckedPoint(Origin + Right.Multiply(x * FeetPerEditorUnit) - Up.Multiply(y * FeetPerEditorUnit));
    public XYZ PaperPoint(double x, double y) => TableNative.CheckedPoint(Origin + Right.Multiply(x) - Up.Multiply(y));
}

internal sealed class TableBounds
{
    private bool _initialized;
    public XYZ Min { get; private set; } = XYZ.Zero;
    public XYZ Max { get; private set; } = XYZ.Zero;
    public void Include(XYZ point)
    {
        if (!XYZ.IsWithinLengthLimits(point)) throw new InvalidOperationException("The table extends outside Revit's model coordinate limits.");
        if (!_initialized) { Min = point; Max = point; _initialized = true; return; }
        Min = new XYZ(Math.Min(Min.X, point.X), Math.Min(Min.Y, point.Y), Math.Min(Min.Z, point.Z));
        Max = new XYZ(Math.Max(Max.X, point.X), Math.Max(Max.Y, point.Y), Math.Max(Max.Z, point.Z));
    }
    public void Include(TableFrame frame, double width, double height)
    {
        Include(frame.Point(0, 0)); Include(frame.Point(width, 0));
        Include(frame.Point(width, height)); Include(frame.Point(0, height));
    }
    public TablePointData MinData => TableNative.PointData(Min);
    public TablePointData MaxData => TableNative.PointData(Max);
}

internal static class TableNative
{
    public const double MillimetersPerInch = 25.4;
    public const double EditorDpi = 96;
    public const double MillimetersPerFoot = 304.8;
    public const double CellPaddingEditorUnits = 2;
    public const double Epsilon = 1e-8;
    public const int MaximumGeometryObjects = 100_000;
    public static double PixelsToPaperFeet(double pixels) => pixels * MillimetersPerInch / EditorDpi / MillimetersPerFoot;
    public static TablePointData PointData(XYZ point) => new() { X = point.X, Y = point.Y, Z = point.Z };
    public static XYZ Xyz(TablePointData? point) => point is null ? XYZ.Zero : new XYZ(point.X, point.Y, point.Z);
    public static XYZ Direction(TablePointData point, string description)
    {
        var vector = Xyz(point);
        if (vector.IsZeroLength() || !double.IsFinite(vector.GetLength()))
            throw new InvalidOperationException($"The saved table has an invalid {description} direction.");
        return vector.Normalize();
    }
    public static XYZ CheckedPoint(XYZ point)
    {
        if (!XYZ.IsWithinLengthLimits(point)) throw new InvalidOperationException("The table extends outside Revit's model coordinate limits.");
        return point;
    }
    public static ElementId Id(string value)
    {
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0)
            throw new InvalidOperationException("The saved table contains an invalid element ID.");
        return new ElementId(id);
    }
    public static View View(Document document, TableRecord record)
    {
        Element? element = null;
        if (!string.IsNullOrWhiteSpace(record.ViewUniqueId)) element = document.GetElement(record.ViewUniqueId);
        if (element is not Autodesk.Revit.DB.View && !string.IsNullOrWhiteSpace(record.ViewId)) element = document.GetElement(Id(record.ViewId));
        return element as Autodesk.Revit.DB.View
            ?? throw new InvalidOperationException("The view that owns this table no longer exists. Open the original view and try again.");
    }
    public static string IdText(ElementId id) => id.Value.ToString(CultureInfo.InvariantCulture);
    public static void CheckGeometryCount(int count)
    {
        if (count > MaximumGeometryObjects)
            throw new InvalidOperationException($"The table needs more than {MaximumGeometryObjects:N0} geometry objects. Shorten the text or reduce the table size.");
    }
}

internal sealed class TableFailures : IFailuresPreprocessor
{
    public List<string> Messages { get; } = new();
    public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
    {
        foreach (var failure in accessor.GetFailureMessages()) Messages.Add(failure.GetDescriptionText());
        return Messages.Count > 0 ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
    }
}

internal static class TableTransaction
{
    public static T Run<T>(Document document, string name, Func<T> action)
    {
        if (document is null) throw new ArgumentNullException(nameof(document));
        if (action is null) throw new ArgumentNullException(nameof(action));
        if (document.IsReadOnly || document.IsModifiable)
            throw new InvalidOperationException("Finish the active edit or transaction before changing a table.");
        using var transaction = new Transaction(document, name);
        var failures = new TableFailures();
        if (transaction.Start() != TransactionStatus.Started)
            throw new InvalidOperationException("Could not start the table transaction. Finish any active edit mode and retry.");
        try
        {
            transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                .SetFailuresPreprocessor(failures).SetClearAfterRollback(true).SetForcedModalHandling(true));
            var result = action();
            document.Regenerate();
            if (transaction.Commit() != TransactionStatus.Committed)
                throw new InvalidOperationException("Revit rolled back the table transaction. " + string.Join("; ", failures.Messages));
            return result;
        }
        catch
        {
            if (transaction.GetStatus() == TransactionStatus.Started && transaction.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not verify rollback of the table transaction. Do not save the project; reopen it and retry.");
            throw;
        }
    }
}
