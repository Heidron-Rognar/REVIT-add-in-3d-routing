using Autodesk.Revit.DB;

namespace SmoothRoute;

// View-specific tables for plans, sections, drafting views and sheets. A detail
// group makes the complete table draggable in Revit; revisions rebuild it in one
// transaction so the add-in never has to edit members outside group edit mode.
internal static class TableAnnotationBuilder
{
    private const double MaximumPaperRowHeight = 1000;

    private sealed class NativeWord
    {
        public NativeWord(TextNote note) { Note = note; }
        public TextNote Note { get; }
        public double Width { get; set; }
        public double Height { get; set; }
    }

    private sealed class JustifiedLine
    {
        public List<NativeWord> Words { get; } = new();
        public double Height { get; set; }
        public bool IsLastInParagraph { get; set; }
    }

    private sealed class TextMetrics
    {
        public TextMetrics(double lineHeight, double spaceWidth) { LineHeight = lineHeight; SpaceWidth = spaceWidth; }
        public double LineHeight { get; }
        public double SpaceWidth { get; }
    }

    private sealed class CellBuild
    {
        public CellBuild(TableCell cell, double contentWidth) { Cell = cell; ContentWidth = contentWidth; }
        public TableCell Cell { get; }
        public double ContentWidth { get; }
        public ElementId TypeId { get; set; } = ElementId.InvalidElementId;
        public double LineHeight { get; set; }
        public double SpaceWidth { get; set; }
        public TextNote? Note { get; set; }
        public List<List<NativeWord>>? Paragraphs { get; set; }
        public List<JustifiedLine>? Lines { get; set; }
        public double RequiredHeight { get; set; }
    }

    private sealed class BuiltAnnotation
    {
        public BuiltAnnotation(Group group, int textNoteCount) { Group = group; TextNoteCount = textNoteCount; }
        public Group Group { get; }
        public int TextNoteCount { get; }
    }

    public static TableBuildResult Create(Document document, View view, XYZ origin,
        TableModel model, TableRecord record)
    {
        var built = Build(document, view, origin, model, record);
        TableStore.Write(built.Group, record);
        return new TableBuildResult(built.Group.Id.Value, record.Id, record.Kind,
            model.RowCount, model.ColumnCount, built.TextNoteCount);
    }

    public static TableBuildResult Update(Document document, Element controller, View view,
        TableRecord record, TableModel model)
    {
        if (controller is not Group group) throw new InvalidOperationException("The saved annotation table is not a detail group.");
        var anchor = Anchor(document, group, record);
        var origin = CurrentOrigin(anchor, record);
        var memberIds = group.UngroupMembers().ToList();
        DeleteMembers(document, memberIds);
        // Build uses the same ID and owner view, but a fresh group and fresh member IDs.
        var built = Build(document, view, origin, model, record);
        TableStore.Write(built.Group, record);
        return new TableBuildResult(built.Group.Id.Value, record.Id, record.Kind,
            model.RowCount, model.ColumnCount, built.TextNoteCount);
    }

    public static void Delete(Document document, Element controller, TableRecord record)
    {
        if (controller is not Group group) throw new InvalidOperationException("The saved annotation table is not a detail group.");
        var memberIds = group.UngroupMembers().ToList();
        DeleteMembers(document, memberIds);
    }

    private static BuiltAnnotation Build(Document document, View view, XYZ origin,
        TableModel model, TableRecord record)
    {
        if (view is View3D) throw new InvalidOperationException("Use the model-table builder for 3D views.");
        // Layout below stays in paper feet (TextNote widths/heights are paper
        // units); TableFrame.ModelPoint converts those offsets to the model
        // coordinates Revit expects for Coord and detail curves, including
        // the live view scale in scaled plan/section views.
        var frame = new TableFrame(view, origin, false, record);
        var textTypes = new TableAnnotationTextTypes(document, model.ScaleFactor);
        var created = new List<Element>();
        var bounds = new TableBounds();
        var padding = TableNative.PixelsToPaperFeet(TableNative.CellPaddingEditorUnits * model.ScaleFactor);
        var columnWidths = model.ColumnWidths.Select(width => TableNative.PixelsToPaperFeet(width * model.ScaleFactor)).ToArray();
        var minimumRowHeights = model.RowHeights.Select(height => TableNative.PixelsToPaperFeet(height * model.ScaleFactor)).ToArray();
        var builds = new CellBuild?[model.RowCount, model.ColumnCount];
        var textNoteCount = 0;
        var metrics = new Dictionary<long, TextMetrics>();

        // Measure each actual text type. Temporary notes are removed before commit,
        // and justified cells use their own font's line and space widths.
        TextMetrics MetricsFor(ElementId typeId)
        {
            if (metrics.TryGetValue(typeId.Value, out var cached)) return cached;
            TextNote? measureX = null; TextNote? measureXX = null;
            try
            {
                using (var options = Options(typeId, HorizontalTextAlignment.Left, VerticalTextAlignment.Top))
                {
                    measureX = TextNote.Create(document, view.Id, origin, "x", options);
                    measureXX = TextNote.Create(document, view.Id, origin, "x x", options);
                }
                document.Regenerate();
                var lineHeight = Positive(measureX.Height, "text line height");
                var spaceWidth = measureXX.Width - 2 * measureX.Width;
                if (!double.IsFinite(spaceWidth) || spaceWidth <= TableNative.Epsilon) spaceWidth = lineHeight * 0.35;
                var result = new TextMetrics(lineHeight, spaceWidth);
                metrics[typeId.Value] = result;
                return result;
            }
            finally
            {
                if (measureX is not null && document.GetElement(measureX.Id) is not null) document.Delete(measureX.Id);
                if (measureXX is not null && document.GetElement(measureXX.Id) is not null) document.Delete(measureXX.Id);
            }
        }

        for (var row = 0; row < model.RowCount; row++)
        {
            for (var column = 0; column < model.ColumnCount; column++)
            {
                var cell = model.Cell(row, column);
                var contentWidth = columnWidths[column] - 2 * padding;
                if (contentWidth <= TableNative.Epsilon)
                    throw new InvalidOperationException($"Column {column + 1} is too narrow for cell padding. Drag it wider.");
                var build = new CellBuild(cell, contentWidth); builds[row, column] = build;
                if (cell.Text.Length == 0) continue;
                build.TypeId = textTypes.GetTypeId(cell.Style);
                if (cell.HorizontalAlignment == TableHorizontalAlignment.Justify)
                {
                    var cellMetrics = MetricsFor(build.TypeId);
                    build.LineHeight = cellMetrics.LineHeight; build.SpaceWidth = cellMetrics.SpaceWidth;
                    build.Paragraphs = new List<List<NativeWord>>();
                    foreach (var paragraph in TableLayout.SplitParagraphs(cell.Text))
                    {
                        var words = new List<NativeWord>();
                        foreach (var word in TableLayout.Words(paragraph))
                        {
                            using var options = Options(build.TypeId, HorizontalTextAlignment.Left, VerticalTextAlignment.Top);
                            var note = TextNote.Create(document, view.Id, origin, word, options);
                            words.Add(new NativeWord(note)); created.Add(note); textNoteCount++;
                        }
                        build.Paragraphs.Add(words);
                    }
                }
                else
                {
                    var minimum = TextNote.GetMinimumAllowedWidth(document, build.TypeId);
                    var maximum = TextNote.GetMaximumAllowedWidth(document, build.TypeId);
                    if (contentWidth > maximum + TableNative.Epsilon)
                        throw new InvalidOperationException($"Column {column + 1} is wider than Revit allows for text notes.");
                    // Revit enforces a minimum TextNote width. If the user makes a
                    // narrower cell, keep the cell grid narrow and let text overflow
                    // rather than rejecting the revision or shrinking the font.
                    var noteWidth = Math.Max(contentWidth, minimum);
                    using var options = Options(build.TypeId, RevitHorizontal(cell.HorizontalAlignment), VerticalTextAlignment.Top);
                    var note = TextNote.Create(document, view.Id, origin, noteWidth, RevitText(cell.Text), options);
                    build.Note = note; created.Add(note); textNoteCount++;
                }
            }
        }
        document.Regenerate();

        for (var row = 0; row < model.RowCount; row++)
        {
            for (var column = 0; column < model.ColumnCount; column++)
            {
                var build = builds[row, column] ?? throw new InvalidOperationException("A table cell was not initialized.");
                if (build.Note is { } note)
                {
                    build.RequiredHeight = Positive(note.Height, "cell text height") + 2 * padding;
                    continue;
                }
                if (build.Paragraphs is not { } paragraphs) continue;
                var lines = new List<JustifiedLine>();
                foreach (var paragraph in paragraphs)
                {
                    if (paragraph.Count == 0)
                    {
                        lines.Add(new JustifiedLine { Height = build.LineHeight, IsLastInParagraph = true });
                        continue;
                    }
                    foreach (var word in paragraph)
                    {
                        word.Width = Positive(word.Note.Width, "word width");
                        word.Height = Positive(word.Note.Height, "word height");
                    }
                    var indices = TableLayout.WrapWordIndices(paragraph.Select(word => word.Width).ToArray(), build.ContentWidth, build.SpaceWidth);
                    for (var lineIndex = 0; lineIndex < indices.Count; lineIndex++)
                    {
                        var line = new JustifiedLine { IsLastInParagraph = lineIndex == indices.Count - 1 };
                        foreach (var index in indices[lineIndex]) line.Words.Add(paragraph[index]);
                        line.Height = Math.Max(build.LineHeight, line.Words.Max(word => word.Height)) + build.LineHeight * 0.15;
                        lines.Add(line);
                    }
                }
                build.Lines = lines;
                build.RequiredHeight = lines.Sum(line => line.Height) + 2 * padding;
            }
        }

        var rowHeights = minimumRowHeights.ToArray();
        for (var row = 0; row < model.RowCount; row++)
        {
            var required = 0d;
            for (var column = 0; column < model.ColumnCount; column++)
                required = Math.Max(required, builds[row, column]!.RequiredHeight);
            if (!model.FixedRowHeights) rowHeights[row] = Math.Max(rowHeights[row], required);
            if (!double.IsFinite(rowHeights[row]) || rowHeights[row] > MaximumPaperRowHeight)
                throw new InvalidOperationException($"Row {row + 1} is too tall for Revit. Shorten its text or widen its columns.");
        }
        var rectangles = TableLayout.CellRectangles(columnWidths, rowHeights);

        for (var row = 0; row < model.RowCount; row++)
        {
            for (var column = 0; column < model.ColumnCount; column++)
            {
                var build = builds[row, column]!; var rectangle = rectangles[row * model.ColumnCount + column];
                if (build.Note is { } note)
                {
                    var textX = build.Cell.HorizontalAlignment switch
                    {
                        TableHorizontalAlignment.Left => rectangle.Left + padding,
                        TableHorizontalAlignment.Center => rectangle.Left + rectangle.Width / 2,
                        TableHorizontalAlignment.Right => rectangle.Right - padding,
                        _ => throw new InvalidOperationException("Justified cells must use word layout.")
                    };
                    var textY = TableLayout.VerticalBlockTop(rectangle.Top, rectangle.Height, padding, note.Height, build.Cell.VerticalAlignment);
                    note.HorizontalAlignment = RevitHorizontal(build.Cell.HorizontalAlignment);
                    note.VerticalAlignment = VerticalTextAlignment.Top;
                    note.Coord = frame.ModelPoint(textX, textY);
                }
                else if (build.Lines is { } lines)
                {
                    var blockHeight = lines.Sum(line => line.Height);
                    var lineTop = TableLayout.VerticalBlockTop(rectangle.Top, rectangle.Height, padding, blockHeight, build.Cell.VerticalAlignment);
                    foreach (var line in lines)
                    {
                        var naturalWidth = line.Words.Sum(word => word.Width) + build.SpaceWidth * Math.Max(0, line.Words.Count - 1);
                        // Very narrow cells may not contain an indivisible word.
                        // Keep its original font size and let it extend past the grid.
                        var offsets = TableLayout.JustifiedOffsets(line.Words.Select(word => word.Width).ToArray(),
                            build.ContentWidth, build.SpaceWidth, justify: !line.IsLastInParagraph);
                        for (var index = 0; index < line.Words.Count; index++)
                        {
                            var word = line.Words[index];
                            word.Note.HorizontalAlignment = HorizontalTextAlignment.Left;
                            word.Note.VerticalAlignment = VerticalTextAlignment.Top;
                            word.Note.Coord = frame.ModelPoint(rectangle.Left + padding + offsets[index], lineTop);
                        }
                        lineTop += line.Height;
                    }
                }
            }
        }

        // Create the grid first. Its first vertical line starts at the picked origin
        // and is the stable anchor used to follow a native detail-group move.
        DetailCurve? anchor = null; XYZ? anchorStart = null; XYZ? anchorDirection = null;
        var totalWidth = columnWidths.Sum(); var totalHeight = rowHeights.Sum();
        void AddGridLine(double x1, double y1, double x2, double y2)
        {
            var start = frame.ModelPoint(x1, y1); var end = frame.ModelPoint(x2, y2);
            bounds.Include(start); bounds.Include(end);
            if (start.DistanceTo(end) <= TableNative.Epsilon) return;
            var detail = document.Create.NewDetailCurve(view, Line.CreateBound(start, end));
            created.Add(detail);
            if (anchor is null)
            {
                anchor = detail; anchorStart = start;
                anchorDirection = (end - start).Normalize();
            }
        }
        foreach (var segment in TableLayout.GridSegments(columnWidths, rowHeights))
            AddGridLine(segment.X1, segment.Y1, segment.X2, segment.Y2);
        bounds.Include(frame.ModelPoint(0, 0)); bounds.Include(frame.ModelPoint(totalWidth, 0));
        bounds.Include(frame.ModelPoint(totalWidth, totalHeight)); bounds.Include(frame.ModelPoint(0, totalHeight));
        if (anchor is null || anchorStart is null || anchorDirection is null)
            throw new InvalidOperationException("Revit did not create the table grid.");
        document.Regenerate();
        var group = document.Create.NewGroup(created.Select(element => element.Id).ToList());
        group.GroupType.Name = "SmoothRoute Table " + record.Id.Substring(0, Math.Min(8, record.Id.Length));
        record.Table = TableSerialization.Snapshot(model);
        record.Origin = TableNative.PointData(origin);
        record.BoundsMin = bounds.MinData; record.BoundsMax = bounds.MaxData;
        record.AnchorElementId = TableNative.IdText(anchor.Id);
        record.AnchorUniqueId = anchor.UniqueId;
        record.AnchorLocal = TableNative.PointData(XYZ.Zero);
        record.AnchorDirection = TableNative.PointData(anchorDirection);
        return new BuiltAnnotation(group, textNoteCount);
    }

    private static DetailCurve Anchor(Document document, Group group, TableRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.AnchorElementId) && string.IsNullOrWhiteSpace(record.AnchorUniqueId))
            throw new InvalidOperationException("The saved table has no draggable grid anchor.");
        Element? anchorElement = null;
        if (!string.IsNullOrWhiteSpace(record.AnchorUniqueId)) anchorElement = document.GetElement(record.AnchorUniqueId);
        if (anchorElement is not DetailCurve && !string.IsNullOrWhiteSpace(record.AnchorElementId))
            anchorElement = document.GetElement(TableNative.Id(record.AnchorElementId));
        if (anchorElement is not DetailCurve anchor)
            throw new InvalidOperationException("The table's grid anchor is missing. Select another table member and retry.");
        if (!group.GetMemberIds().Contains(anchor.Id))
            throw new InvalidOperationException("This table appears to have been copied or damaged. Its saved anchor belongs to another group; create a new table instead of editing it.");
        return anchor;
    }

    private static XYZ CurrentOrigin(DetailCurve anchor, TableRecord record)
    {
        if (anchor.Location is not LocationCurve location)
            throw new InvalidOperationException("The table's grid anchor has no editable location curve.");
        var curve = location.Curve; var start = curve.GetEndPoint(0); var end = curve.GetEndPoint(1);
        var direction = (end - start).Normalize(); var savedDirection = TableNative.Xyz(record.AnchorDirection);
        if (!savedDirection.IsZeroLength() && direction.DotProduct(savedDirection.Normalize()) < 0.999)
            throw new InvalidOperationException("The table appears to have been rotated. Recreate it if you want to change its orientation.");
        return start - TableNative.Xyz(record.AnchorLocal);
    }

    private static void DeleteMembers(Document document, IEnumerable<ElementId> memberIds)
    {
        foreach (var id in memberIds)
            if (document.GetElement(id) is not null) document.Delete(id);
    }

    private static TextNoteOptions Options(ElementId typeId, HorizontalTextAlignment horizontal, VerticalTextAlignment vertical) => new(typeId)
    {
        HorizontalAlignment = horizontal, VerticalAlignment = vertical
    };

    private static HorizontalTextAlignment RevitHorizontal(TableHorizontalAlignment alignment) => alignment switch
    {
        TableHorizontalAlignment.Left => HorizontalTextAlignment.Left,
        TableHorizontalAlignment.Center => HorizontalTextAlignment.Center,
        TableHorizontalAlignment.Right => HorizontalTextAlignment.Right,
        _ => throw new ArgumentOutOfRangeException(nameof(alignment))
    };

    private static string RevitText(string text) => TableLayout.TextNoteLineBreaks(text);
    private static double Positive(double value, string description) =>
        double.IsFinite(value) && value > TableNative.Epsilon ? value : throw new InvalidOperationException($"Revit returned an invalid {description}.");
}
