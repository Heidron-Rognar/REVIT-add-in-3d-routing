using Autodesk.Revit.DB;

namespace SmoothRoute;

internal static class TableRevitBuilder
{
    private const double MaximumPaperRowHeight = 1000; // feet; defensive API limit

    private sealed class VectorCellBuild
    {
        public VectorCellBuild(TableVectorCellText? text, double padding) { Text = text; Padding = padding; }
        public TableVectorCellText? Text { get; }
        private double Padding { get; }
        public double RequiredHeight => (Text?.Height ?? 0) + 2 * Padding;
    }

    private sealed class ModelGeometryPart
    {
        public ModelGeometryPart(int? color = null, bool isGrid = false) { Color = color; IsGrid = isGrid; }
        public List<Curve> Curves { get; } = new();
        public int? Color { get; }
        public bool IsGrid { get; }
    }

    private sealed class ModelGeometry
    {
        public ModelGeometry(List<ModelGeometryPart> parts, TableBounds bounds, int textCount)
        { Parts = parts; Bounds = bounds; TextCount = textCount; }
        public List<ModelGeometryPart> Parts { get; }
        public IEnumerable<Curve> Curves => Parts.SelectMany(part => part.Curves);
        public TableBounds Bounds { get; }
        public int TextCount { get; }
        public bool HasExplicitTextColor => Parts.Any(part => part.Color is not null && part.Curves.Count > 0);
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
                if (controller is DirectShape shape)
                {
                    document.Delete(shape.Id);
                }
                else if (controller is Group group)
                {
                    var memberIds = group.UngroupMembers().ToList();
                    foreach (var id in memberIds)
                        if (document.GetElement(id) is not null) document.Delete(id);
                }
                else throw new InvalidOperationException("The saved table controller is not a model table.");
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
        return CreateModelRepresentation(document, view, origin, model, record, frame, built);
    }

    private static TableBuildResult CreateModelRepresentation(Document document, View3D view, XYZ origin,
        TableModel model, TableRecord record, TableFrame frame, ModelGeometry built)
    {
        var baseName = "SmoothRoute Table " + record.Id.Substring(0, Math.Min(8, record.Id.Length));
        if (!built.HasExplicitTextColor)
        {
            var shape = CreateModelShape(document, built.Curves, baseName);
            ClearModelAnchor(record);
            WriteModelRecord(shape, record, model, origin, built);
            return new TableBuildResult(shape.Id.Value, record.Id, record.Kind,
                model.RowCount, model.ColumnCount, built.TextCount);
        }

        // A DirectShape has one top-level model category and cannot use line
        // subcategories for individual cells. Separate colored elements plus
        // view overrides provide per-cell RGB without changing the table grid.
        var shapes = new List<DirectShape>(); DirectShape? gridShape = null;
        var coloredShapes = new List<(string UniqueId, int Color)>();
        foreach (var part in built.Parts)
        {
            if (part.Curves.Count == 0) continue;
            var suffix = part.Color is { } rgb ? $" #{rgb:X6}" : "";
            var shape = CreateModelShape(document, part.Curves, baseName + suffix);
            if (part.IsGrid) gridShape = shape;
            if (part.Color is { } color) coloredShapes.Add((shape.UniqueId, color));
            shapes.Add(shape);
        }
        if (gridShape is null || shapes.Count == 0)
            throw new InvalidOperationException("Revit could not create the colored table geometry.");
        var gridId = gridShape.Id;
        var gridUniqueId = gridShape.UniqueId;
        document.Regenerate();
        var group = document.Create.NewGroup(shapes.Select(shape => shape.Id).ToList());
        group.GroupType.Name = baseName;
        document.Regenerate();
        // Apply overrides to the grouped members, not just the group. This also
        // verifies that Revit retained each member reference after grouping.
        foreach (var colored in coloredShapes)
        {
            if (document.GetElement(colored.UniqueId) is not DirectShape shape)
                throw new InvalidOperationException("Revit lost a colored table member while creating its model group.");
            ApplyModelTextColor(view, shape, colored.Color);
        }
        record.AnchorElementId = TableNative.IdText(gridId);
        record.AnchorUniqueId = gridUniqueId;
        record.AnchorLocal = TableNative.PointData(XYZ.Zero);
        record.AnchorDirection = TableNative.PointData(frame.Up);
        WriteModelRecord(group, record, model, origin, built);
        return new TableBuildResult(group.Id.Value, record.Id, record.Kind,
            model.RowCount, model.ColumnCount, built.TextCount);
    }

    private static DirectShape CreateModelShape(Document document, IEnumerable<Curve> curves, string name)
    {
        var shape = DirectShape.CreateElement(document, new ElementId(BuiltInCategory.OST_GenericModel));
        shape.Name = name;
        SetModelShape(shape, curves);
        return shape;
    }

    private static void ApplyModelTextColor(View view, DirectShape shape, int rgb)
    {
        var color = new Color((byte)((rgb >> 16) & 0xff), (byte)((rgb >> 8) & 0xff), (byte)(rgb & 0xff));
        var overrides = new OverrideGraphicSettings();
        overrides.SetProjectionLineColor(color);
        overrides.SetCutLineColor(color);
        view.SetElementOverrides(shape.Id, overrides);
    }

    private static void ClearModelAnchor(TableRecord record)
    {
        record.AnchorElementId = ""; record.AnchorUniqueId = "";
        record.AnchorLocal = new TablePointData(); record.AnchorDirection = new TablePointData();
    }

    private static void WriteModelRecord(Element controller, TableRecord record, TableModel model,
        XYZ origin, ModelGeometry built)
    {
        record.Table = TableSerialization.Snapshot(model);
        record.Origin = TableNative.PointData(origin);
        record.BoundsMin = built.Bounds.MinData; record.BoundsMax = built.Bounds.MaxData;
        TableStore.Write(controller, record);
    }

    private static TableBuildResult UpdateModel(Document document, Element controller, View view,
        TableRecord record, TableModel model)
    {
        if (view is not View3D view3D)
            throw new InvalidOperationException("The saved model table is not available in its original 3D view.");
        if (controller is not DirectShape && controller is not Group)
            throw new InvalidOperationException("The saved model table is not a DirectShape or model group.");
        if (controller is Group group) ValidateModelGroupAnchor(document, group, record);
        var origin = CurrentModelOrigin(controller, record);
        var frame = new TableFrame(view3D, origin, true, record);
        if (controller is Group oldGroup)
        {
            var memberIds = oldGroup.UngroupMembers().ToList();
            foreach (var id in memberIds)
                if (document.GetElement(id) is not null) document.Delete(id);
        }
        var built = BuildModelGeometry(document, frame, model);
        if (controller is DirectShape oldShape && !built.HasExplicitTextColor)
        {
            SetModelShape(oldShape, built.Curves);
            ClearModelAnchor(record);
            WriteModelRecord(oldShape, record, model, origin, built);
            return new TableBuildResult(oldShape.Id.Value, record.Id, record.Kind,
                model.RowCount, model.ColumnCount, built.TextCount);
        }
        if (controller is DirectShape shapeToReplace) document.Delete(shapeToReplace.Id);
        return CreateModelRepresentation(document, view3D, origin, model, record, frame, built);
    }

    private static void ValidateModelGroupAnchor(Document document, Group group, TableRecord record)
    {
        var anchor = FindModelAnchor(document, record);
        if (anchor is null || !group.GetMemberIds().Contains(anchor.Id))
            throw new InvalidOperationException("This colored table appears to have been copied or damaged. Its saved anchor belongs to another group; create a new table instead of editing it.");
    }

    private static DirectShape? FindModelAnchor(Document document, TableRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.AnchorElementId) && string.IsNullOrWhiteSpace(record.AnchorUniqueId))
            throw new InvalidOperationException("The saved colored table has no grid anchor.");
        Element? anchor = null;
        if (!string.IsNullOrWhiteSpace(record.AnchorUniqueId)) anchor = document.GetElement(record.AnchorUniqueId);
        if (anchor is not DirectShape && !string.IsNullOrWhiteSpace(record.AnchorElementId))
            anchor = document.GetElement(TableNative.Id(record.AnchorElementId));
        return anchor as DirectShape;
    }

    private static void SetModelShape(DirectShape shape, IEnumerable<Curve> curves)
    {
        using var wireframe = new WireframeBuilder();
        foreach (var curve in curves) wireframe.AddCurve(curve);
        shape.SetShape(wireframe);
    }

    private static XYZ CurrentModelOrigin(Element controller, TableRecord record)
    {
        var oldOrigin = TableNative.Xyz(record.Origin);
        if (controller is Group && FindModelAnchor(controller.Document, record) is { } anchor &&
            TryReadModelAnchorOrigin(anchor, record, out var anchoredOrigin)) return anchoredOrigin;
        var oldMin = TableNative.Xyz(record.BoundsMin); var oldMax = TableNative.Xyz(record.BoundsMax);
        var box = ModelBoundingBox(controller);
        if (box is null)
        {
            if (controller is Group) throw new InvalidOperationException("Revit could not read the colored table's current bounds.");
            return oldOrigin; // A view without a cached box: retain the last saved anchor.
        }
        var oldSize = oldMax - oldMin; var newSize = box.Max - box.Min;
        var tolerance = Math.Max(1e-5, Math.Max(1, oldSize.GetLength()) * 1e-4);
        if (Math.Abs(oldSize.X - newSize.X) > tolerance || Math.Abs(oldSize.Y - newSize.Y) > tolerance ||
            Math.Abs(oldSize.Z - newSize.Z) > tolerance)
            throw new InvalidOperationException("The table appears to have been rotated or resized. Recreate it if you want to change its orientation.");
        return oldOrigin + (box.Min - oldMin);
    }

    private static bool TryReadModelAnchorOrigin(DirectShape anchor, TableRecord record, out XYZ origin)
    {
        origin = XYZ.Zero;
        if (record.RightDirection is not { } rightData || record.UpDirection is not { } upData) return false;
        var right = TableNative.Direction(rightData, "right");
        var up = TableNative.Direction(upData, "up");
        var geometry = anchor.get_Geometry(new Options());
        if (geometry is null) return false;
        Curve? selected = null;
        var selectedRightPosition = double.PositiveInfinity;
        foreach (var item in geometry)
        {
            if (item is not Curve curve) continue;
            var start = curve.GetEndPoint(0); var end = curve.GetEndPoint(1);
            var direction = end - start;
            if (direction.IsZeroLength()) continue;
            direction = direction.Normalize();
            // The first grid member contains only vertical grid lines. The
            // leftmost one starts at the table origin; other vertical lines
            // are offset along the saved view's right direction.
            if (Math.Abs(direction.DotProduct(up)) < 0.999) continue;
            var rightPosition = ((start + end) * 0.5).DotProduct(right);
            if (rightPosition >= selectedRightPosition) continue;
            selected = curve; selectedRightPosition = rightPosition;
        }
        if (selected is null) return false;
        var first = selected.GetEndPoint(0); var second = selected.GetEndPoint(1);
        origin = first.DotProduct(up) >= second.DotProduct(up) ? first : second;
        return XYZ.IsWithinLengthLimits(origin);
    }

    private static BoundingBoxXYZ? ModelBoundingBox(Element controller)
    {
        var box = controller.get_BoundingBox(null);
        if (box is not null || controller is not Group group) return box;
        BoundingBoxXYZ? union = null;
        foreach (var id in group.GetMemberIds())
        {
            var memberBox = controller.Document.GetElement(id)?.get_BoundingBox(null);
            if (memberBox is null) continue;
            if (union is null) { union = memberBox; continue; }
            union.Min = new XYZ(Math.Min(union.Min.X, memberBox.Min.X), Math.Min(union.Min.Y, memberBox.Min.Y), Math.Min(union.Min.Z, memberBox.Min.Z));
            union.Max = new XYZ(Math.Max(union.Max.X, memberBox.Max.X), Math.Max(union.Max.Y, memberBox.Max.Y), Math.Max(union.Max.Z, memberBox.Max.Z));
        }
        return union;
    }

    private static ModelGeometry BuildModelGeometry(Document document, TableFrame frame, TableModel model)
    {
        var padding = TableNative.CellPaddingEditorUnits * model.ScaleFactor;
        var columnWidths = model.ColumnWidths.Select(width => width * model.ScaleFactor).ToArray();
        var builds = new VectorCellBuild?[model.RowCount, model.ColumnCount];
        for (var row = 0; row < model.RowCount; row++)
        {
            for (var column = 0; column < model.ColumnCount; column++)
            {
                var cell = model.Cell(row, column);
                var contentWidth = columnWidths[column] - 2 * padding;
                if (contentWidth <= TableNative.Epsilon)
                    throw new InvalidOperationException($"Column {column + 1} is too narrow for cell padding. Drag it wider.");
                builds[row, column] = new VectorCellBuild(cell.Text.Length == 0
                    ? null : TableVectorText.Measure(cell.Text, contentWidth, cell.HorizontalAlignment, cell.Style, TableVectorText.EditorFontSize * model.ScaleFactor), padding);
            }
        }

        // Editor row heights are minimums. Wrapped vector text can make a native row taller.
        var rowHeights = model.RowHeights.Select(height => height * model.ScaleFactor).ToArray();
        for (var row = 0; row < model.RowCount; row++)
        {
            var required = 0d;
            for (var column = 0; column < model.ColumnCount; column++)
                required = Math.Max(required, builds[row, column]!.RequiredHeight);
            if (!model.FixedRowHeights) rowHeights[row] = Math.Max(rowHeights[row], required);
            if (!double.IsFinite(rowHeights[row]) || rowHeights[row] * TableNative.PixelsToPaperFeet(1) > MaximumPaperRowHeight)
                throw new InvalidOperationException($"Row {row + 1} is too tall for Revit. Shorten its text or widen its columns.");
        }
        var rectangles = TableLayout.CellRectangles(columnWidths, rowHeights);
        var parts = new List<ModelGeometryPart>();
        var gridPart = new ModelGeometryPart(isGrid: true); parts.Add(gridPart);
        ModelGeometryPart? defaultTextPart = null;
        var colorParts = new Dictionary<int, ModelGeometryPart>();
        ModelGeometryPart TextPart(TableCell cell)
        {
            // Black is the original vector-text brush. Keeping black cells in
            // the default part avoids unnecessary groups; every non-black RGB
            // value gets its own element and view-specific override.
            if (cell.Style is null || cell.Style.IsLegacyDefault || cell.Style.Color == TableTextStyle.DefaultColor)
            {
                if (defaultTextPart is null)
                {
                    defaultTextPart = new ModelGeometryPart(); parts.Add(defaultTextPart);
                }
                return defaultTextPart;
            }
            var color = cell.Style.Color;
            if (!colorParts.TryGetValue(color, out var part))
            {
                part = new ModelGeometryPart(color); colorParts.Add(color, part); parts.Add(part);
            }
            return part;
        }
        var bounds = new TableBounds();
        var totalWidth = columnWidths.Sum(); var totalHeight = rowHeights.Sum();
        var shortTolerance = Math.Max(document.Application.ShortCurveTolerance, TableNative.Epsilon);
        var curveCount = 0;
        void AddCurve(Curve curve, ModelGeometryPart part)
        {
            part.Curves.Add(curve); curveCount++;
            TableNative.CheckGeometryCount(curveCount);
        }
        void AddLine(double x1, double y1, double x2, double y2, ModelGeometryPart part)
        {
            var start = frame.Point(x1, y1); var end = frame.Point(x2, y2);
            bounds.Include(start); bounds.Include(end);
            if (start.DistanceTo(end) <= shortTolerance) return;
            AddCurve(Line.CreateBound(start, end), part);
        }
        var x = 0d;
        for (var column = 0; column <= model.ColumnCount; column++)
        {
            AddLine(x, 0, x, totalHeight, gridPart);
            if (column < model.ColumnCount) x += columnWidths[column];
        }
        var y = 0d;
        for (var row = 0; row <= model.RowCount; row++)
        {
            AddLine(0, y, totalWidth, y, gridPart);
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
                var part = TextPart(cell);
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
                        AddCurve(Line.CreateBound(points[index - 1], points[index]), part);
                    }
                }
                textCount++;
            }
        }
        return new ModelGeometry(parts, bounds, textCount);
    }
}
