using Autodesk.Revit.DB;

namespace SmoothRoute;

internal static class TableRevitBuilder
{
    private const double MaximumPaperRowHeight = 1000; // feet; defensive API limit

    private sealed class VectorCellBuild
    {
        public VectorCellBuild(TableVectorCellText? text) { Text = text; }
        public TableVectorCellText? Text { get; }
        public double RequiredHeight => (Text?.Height ?? 0) + 2 * TableNative.CellPaddingEditorUnits;
    }

    private sealed class ModelGeometry
    {
        public ModelGeometry(List<GeometryObject> geometry, TableBounds bounds, int textCount)
        { Geometry = geometry; Bounds = bounds; TextCount = textCount; }
        public List<GeometryObject> Geometry { get; }
        public TableBounds Bounds { get; }
        public int TextCount { get; }
    }

    public static TableBuildResult Create(Document document, View view, XYZ origin, TableModel model)
    {
        Validate(document, view, origin, model);
        if (view is View3D { IsPerspective: true })
            throw new InvalidOperationException("Perspective 3D views do not have a usable scale. Open an orthographic 3D view.");
        var modelSpace = view is View3D;
        var record = NewRecord(view, origin, model, modelSpace ? "Model" : "Annotation");
        return TableTransaction.Run(document, "SmoothRoute — Create table", () =>
            modelSpace
                ? CreateModel(document, (View3D)view, origin, model, record)
                : TableAnnotationBuilder.Create(document, view, origin, model, record));
    }

    public static TableBuildResult Update(Document document, Element controller, TableRecord record, TableModel model)
    {
        if (document is null) throw new ArgumentNullException(nameof(document));
        if (controller is null) throw new ArgumentNullException(nameof(controller));
        if (record is null) throw new ArgumentNullException(nameof(record));
        if (model is null) throw new ArgumentNullException(nameof(model));
        model.Validate();
        if (controller.Document.Equals(document) == false) throw new ArgumentException("The table belongs to another document.", nameof(controller));
        return TableTransaction.Run(document, "SmoothRoute — Update table", () =>
        {
            var view = TableNative.View(document, record);
            return record.Kind switch
            {
                "Model" => UpdateModel(document, controller, view, record, model),
                "Annotation" => TableAnnotationBuilder.Update(document, controller, view, record, model),
                _ => throw new InvalidOperationException("The saved table representation is unknown.")
            };
        });
    }

    public static void Delete(Document document, Element controller, TableRecord record)
    {
        if (document is null) throw new ArgumentNullException(nameof(document));
        if (controller is null) throw new ArgumentNullException(nameof(controller));
        if (record is null) throw new ArgumentNullException(nameof(record));
        if (!controller.Document.Equals(document)) throw new ArgumentException("The table belongs to another document.", nameof(controller));
        TableTransaction.Run(document, "SmoothRoute — Delete table", () =>
        {
            if (record.Kind == "Model")
            {
                if (controller is not DirectShape) throw new InvalidOperationException("The saved table controller is not a model table.");
                document.Delete(controller.Id);
            }
            else if (record.Kind == "Annotation")
            {
                TableAnnotationBuilder.Delete(document, controller, record);
            }
            else throw new InvalidOperationException("The saved table representation is unknown.");
            return 0;
        });
    }

    private static void Validate(Document document, View view, XYZ origin, TableModel model)
    {
        if (document is null) throw new ArgumentNullException(nameof(document));
        if (view is null) throw new ArgumentNullException(nameof(view));
        if (origin is null) throw new ArgumentNullException(nameof(origin));
        if (model is null) throw new ArgumentNullException(nameof(model));
        if (view.IsTemplate) throw new InvalidOperationException("Open a normal view, not a view template.");
        if (document.IsFamilyDocument) throw new InvalidOperationException("Open a project document, not a family document.");
        model.Validate();
        if (!XYZ.IsWithinLengthLimits(origin)) throw new ArgumentException("The table origin is outside Revit's model coordinate limits.", nameof(origin));
    }

    private static TableRecord NewRecord(View view, XYZ origin, TableModel model, string kind) => new()
    {
        Id = Guid.NewGuid().ToString("N"), Kind = kind, ViewId = TableNative.IdText(view.Id), ViewUniqueId = view.UniqueId,
        Table = TableSerialization.Snapshot(model), Origin = TableNative.PointData(origin),
        RightDirection = TableNative.PointData(view.RightDirection.Normalize()),
        UpDirection = TableNative.PointData(view.UpDirection.Normalize()),
        ViewScale = kind == "Model" ? view.Scale : null
    };

    private static TableBuildResult CreateModel(Document document, View3D view, XYZ origin,
        TableModel model, TableRecord record)
    {
        var frame = new TableFrame(view, origin, true);
        var built = BuildModelGeometry(document, frame, model);
        var shape = DirectShape.CreateElement(document, new ElementId(BuiltInCategory.OST_GenericModel));
        shape.Name = "SmoothRoute Table " + record.Id.Substring(0, Math.Min(8, record.Id.Length));
        SetModelShape(shape, built);
        record.Origin = TableNative.PointData(origin);
        record.BoundsMin = built.Bounds.MinData; record.BoundsMax = built.Bounds.MaxData;
        TableStore.Write(shape, record);
        return new TableBuildResult(shape.Id.Value, record.Id, record.Kind, model.RowCount, model.ColumnCount, built.TextCount);
    }

    private static TableBuildResult UpdateModel(Document document, Element controller, View view,
        TableRecord record, TableModel model)
    {
        if (controller is not DirectShape shape)
            throw new InvalidOperationException("The saved model table is not a DirectShape.");
        if (view is not View3D view3D)
            throw new InvalidOperationException("The saved model table is not available in its original 3D view.");
        var origin = CurrentModelOrigin(shape, record);
        var built = BuildModelGeometry(document, new TableFrame(view3D, origin, true, record), model);
        SetModelShape(shape, built);
        record.Table = TableSerialization.Snapshot(model);
        record.Origin = TableNative.PointData(origin);
        record.BoundsMin = built.Bounds.MinData; record.BoundsMax = built.Bounds.MaxData;
        TableStore.Write(shape, record);
        return new TableBuildResult(shape.Id.Value, record.Id, record.Kind, model.RowCount, model.ColumnCount, built.TextCount);
    }

    private static void SetModelShape(DirectShape shape, ModelGeometry built)
    {
        using var wireframe = new WireframeBuilder();
        foreach (var geometry in built.Geometry)
        {
            if (geometry is not Curve curve)
                throw new InvalidOperationException("The table contains unsupported geometry.");
            wireframe.AddCurve(curve);
        }
        shape.SetShape(wireframe);
    }

    private static XYZ CurrentModelOrigin(DirectShape shape, TableRecord record)
    {
        var oldOrigin = TableNative.Xyz(record.Origin);
        var oldMin = TableNative.Xyz(record.BoundsMin); var oldMax = TableNative.Xyz(record.BoundsMax);
        var box = shape.get_BoundingBox(null);
        if (box is null) return oldOrigin; // A view without a cached box: retain the last saved anchor.
        var oldSize = oldMax - oldMin; var newSize = box.Max - box.Min;
        var tolerance = Math.Max(1e-5, Math.Max(1, oldSize.GetLength()) * 1e-4);
        if (Math.Abs(oldSize.X - newSize.X) > tolerance || Math.Abs(oldSize.Y - newSize.Y) > tolerance ||
            Math.Abs(oldSize.Z - newSize.Z) > tolerance)
            throw new InvalidOperationException("The table appears to have been rotated or resized. Recreate it if you want to change its orientation.");
        return oldOrigin + (box.Min - oldMin);
    }

    private static ModelGeometry BuildModelGeometry(Document document, TableFrame frame, TableModel model)
    {
        var padding = TableNative.CellPaddingEditorUnits;
        var builds = new VectorCellBuild?[model.RowCount, model.ColumnCount];
        for (var row = 0; row < model.RowCount; row++)
        {
            for (var column = 0; column < model.ColumnCount; column++)
            {
                var cell = model.Cell(row, column);
                var contentWidth = model.ColumnWidths[column] - 2 * padding;
                if (contentWidth <= TableNative.Epsilon)
                    throw new InvalidOperationException($"Column {column + 1} is too narrow for cell padding. Drag it wider.");
                builds[row, column] = new VectorCellBuild(cell.Text.Length == 0
                    ? null : TableVectorText.Measure(cell.Text, contentWidth, cell.HorizontalAlignment));
            }
        }

        // Editor row heights are minimums. Wrapped vector text can make a native row taller.
        var rowHeights = model.RowHeights.ToArray();
        for (var row = 0; row < model.RowCount; row++)
        {
            var required = 0d;
            for (var column = 0; column < model.ColumnCount; column++)
                required = Math.Max(required, builds[row, column]!.RequiredHeight);
            rowHeights[row] = Math.Max(rowHeights[row], required);
            if (!double.IsFinite(rowHeights[row]) || rowHeights[row] * TableNative.PixelsToPaperFeet(1) > MaximumPaperRowHeight)
                throw new InvalidOperationException($"Row {row + 1} is too tall for Revit. Shorten its text or widen its columns.");
        }
        var rectangles = TableLayout.CellRectangles(model.ColumnWidths, rowHeights);
        var geometry = new List<GeometryObject>();
        var bounds = new TableBounds();
        var totalWidth = model.ColumnWidths.Sum(); var totalHeight = rowHeights.Sum();
        var shortTolerance = Math.Max(document.Application.ShortCurveTolerance, TableNative.Epsilon);
        void AddLine(double x1, double y1, double x2, double y2)
        {
            var start = frame.Point(x1, y1); var end = frame.Point(x2, y2);
            bounds.Include(start); bounds.Include(end);
            if (start.DistanceTo(end) <= shortTolerance) return;
            geometry.Add(Line.CreateBound(start, end));
            TableNative.CheckGeometryCount(geometry.Count);
        }
        var x = 0d;
        for (var column = 0; column <= model.ColumnCount; column++)
        {
            AddLine(x, 0, x, totalHeight);
            if (column < model.ColumnCount) x += model.ColumnWidths[column];
        }
        var y = 0d;
        for (var row = 0; row <= model.RowCount; row++)
        {
            AddLine(0, y, totalWidth, y);
            if (row < model.RowCount) y += rowHeights[row];
        }
        bounds.Include(frame, totalWidth, totalHeight);
        var textCount = 0;
        for (var row = 0; row < model.RowCount; row++)
        {
            for (var column = 0; column < model.ColumnCount; column++)
            {
                var build = builds[row, column]!;
                if (build.Text is not { IsEmpty: false } text) continue;
                var cell = model.Cell(row, column); var rectangle = rectangles[row * model.ColumnCount + column];
                var blockTop = TableLayout.VerticalBlockTop(rectangle.Top, rectangle.Height, padding, text.Height, cell.VerticalAlignment);
                foreach (var polyline in TableVectorText.Flatten(text.Geometry))
                {
                    var points = new List<XYZ>(polyline.Points.Count);
                    foreach (var point in polyline.Points)
                    {
                        var mapped = frame.Point(rectangle.Left + padding + point.X, blockTop + point.Y);
                        points.Add(mapped); bounds.Include(mapped);
                    }
                    for (var index = 1; index < points.Count; index++)
                    {
                        if (points[index - 1].DistanceTo(points[index]) <= shortTolerance) continue;
                        geometry.Add(Line.CreateBound(points[index - 1], points[index]));
                        TableNative.CheckGeometryCount(geometry.Count);
                    }
                }
                textCount++;
            }
        }
        return new ModelGeometry(geometry, bounds, textCount);
    }
}
