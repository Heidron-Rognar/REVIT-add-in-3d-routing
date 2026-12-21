namespace SmoothRoute;

public readonly record struct TableRectangle(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

public readonly record struct TableGridSegment(double X1, double Y1, double X2, double Y2);

// Pure layout helpers use paper-space units. Revit's TextNote.Width and Height are
// also paper-space feet, which keeps the editor and the plotted table consistent.
// Placement is different: TextNote.Coord and DetailCurve coordinates are model/view
// coordinates, so paper offsets must be multiplied by the view scale (see
// PaperToModelScale below) before Revit sees them.
public static class TableLayout
{
    private const double Epsilon = 1e-9;

    public static IReadOnlyList<TableRectangle> CellRectangles(IReadOnlyList<double> columnWidths,
        IReadOnlyList<double> rowHeights)
    {
        if (columnWidths.Count == 0 || rowHeights.Count == 0) throw new ArgumentException("A table needs rows and columns.");
        if (columnWidths.Any(width => !double.IsFinite(width) || width < 0) ||
            rowHeights.Any(height => !double.IsFinite(height) || height < 0))
            throw new ArgumentException("Table sizes must be finite and non-negative.");
        var result = new List<TableRectangle>(columnWidths.Count * rowHeights.Count);
        var top = 0d;
        foreach (var height in rowHeights)
        {
            var left = 0d;
            foreach (var width in columnWidths)
            {
                result.Add(new TableRectangle(left, top, width, height));
                left += width;
            }
            top += height;
        }
        return result;
    }

    // Represent cell boundaries as individual row-height and column-width
    // segments, so every cell edge is explicit in the Revit geometry.
    public static IReadOnlyList<TableGridSegment> GridSegments(IReadOnlyList<double> columnWidths,
        IReadOnlyList<double> rowHeights)
    {
        if (columnWidths.Count == 0 || rowHeights.Count == 0) throw new ArgumentException("A table needs rows and columns.");
        if (columnWidths.Any(width => !double.IsFinite(width) || width <= 0) ||
            rowHeights.Any(height => !double.IsFinite(height) || height <= 0))
            throw new ArgumentException("Grid cell sizes must be finite and positive.");

        var x = new double[columnWidths.Count + 1];
        var y = new double[rowHeights.Count + 1];
        for (var column = 0; column < columnWidths.Count; column++) x[column + 1] = x[column] + columnWidths[column];
        for (var row = 0; row < rowHeights.Count; row++) y[row + 1] = y[row] + rowHeights[row];

        var result = new List<TableGridSegment>(
            (columnWidths.Count + 1) * rowHeights.Count + (rowHeights.Count + 1) * columnWidths.Count);
        for (var column = 0; column <= columnWidths.Count; column++)
            for (var row = 0; row < rowHeights.Count; row++)
                result.Add(new TableGridSegment(x[column], y[row], x[column], y[row + 1]));
        for (var row = 0; row <= rowHeights.Count; row++)
            for (var column = 0; column < columnWidths.Count; column++)
                result.Add(new TableGridSegment(x[column], y[row], x[column + 1], y[row]));
        return result;
    }

    // View.Scale is model feet per paper foot (100 for a 1:100 plan, 48 for
    // 1/4" = 1'-0"). Revit renders TextNote glyphs at paper size times this
    // scale in model coordinates, but DetailCurve geometry and TextNote.Coord
    // are taken verbatim as model coordinates. Annotation placement must
    // therefore multiply paper offsets by the view scale; using the paper
    // numbers directly collapses the grid to 1:1 model size while the text
    // stays at full scaled size, so every cell's text piles up around the
    // picked origin. Sheets already use paper coordinates (scale 1), and a
    // view that reports no scale (0) is treated as 1:1 instead of failing.
    public static double PaperToModelScale(int viewScale, bool isSheetView) =>
        isSheetView || viewScale <= 0 ? 1d : viewScale;

    public static double PaperToModelFeet(double paperFeet, double paperToModelScale)
    {
        if (!double.IsFinite(paperFeet)) throw new ArgumentException("Paper offset must be finite.", nameof(paperFeet));
        if (!double.IsFinite(paperToModelScale) || paperToModelScale <= 0)
            throw new ArgumentException("Paper-to-model scale must be finite and positive.", nameof(paperToModelScale));
        return paperFeet * paperToModelScale;
    }

    // Returns groups of word indices. A word wider than the available width is kept
    // on its own line rather than being silently deleted or split in the middle.
    public static IReadOnlyList<IReadOnlyList<int>> WrapWordIndices(IReadOnlyList<double> wordWidths,
        double availableWidth, double spaceWidth)
    {
        if (!double.IsFinite(availableWidth) || availableWidth < 0) throw new ArgumentException("Available width must be finite and non-negative.", nameof(availableWidth));
        if (!double.IsFinite(spaceWidth) || spaceWidth < 0) throw new ArgumentException("Space width must be finite and non-negative.", nameof(spaceWidth));
        if (wordWidths.Any(width => !double.IsFinite(width) || width < 0)) throw new ArgumentException("Word widths must be finite and non-negative.", nameof(wordWidths));
        var lines = new List<List<int>>();
        if (wordWidths.Count == 0) { lines.Add(new List<int>()); return lines; }
        var current = new List<int>();
        var currentWidth = 0d;
        for (var index = 0; index < wordWidths.Count; index++)
        {
            var candidate = current.Count == 0 ? wordWidths[index] : currentWidth + spaceWidth + wordWidths[index];
            if (current.Count > 0 && candidate > availableWidth + Epsilon)
            {
                lines.Add(current);
                current = new List<int> { index };
                currentWidth = wordWidths[index];
            }
            else
            {
                current.Add(index); currentWidth = candidate;
            }
        }
        if (current.Count > 0) lines.Add(current);
        return lines;
    }

    // Offsets are relative to the left edge of the usable cell. If justify is false
    // (the final line of a paragraph), use natural spaces. If the words do not fit,
    // use natural spaces and let the caller widen the column instead of overlapping glyphs.
    public static IReadOnlyList<double> JustifiedOffsets(IReadOnlyList<double> wordWidths,
        double availableWidth, double spaceWidth, bool justify = true)
    {
        if (!double.IsFinite(availableWidth) || availableWidth < 0) throw new ArgumentException("Available width must be finite and non-negative.", nameof(availableWidth));
        if (!double.IsFinite(spaceWidth) || spaceWidth < 0) throw new ArgumentException("Space width must be finite and non-negative.", nameof(spaceWidth));
        if (wordWidths.Any(width => !double.IsFinite(width) || width < 0)) throw new ArgumentException("Word widths must be finite and non-negative.", nameof(wordWidths));
        if (wordWidths.Count == 0) return Array.Empty<double>();
        if (wordWidths.Count == 1) return new[] { 0d };
        var totalWidth = wordWidths.Sum();
        var naturalWidth = totalWidth + spaceWidth * (wordWidths.Count - 1);
        var gap = justify && naturalWidth <= availableWidth + Epsilon
            ? (availableWidth - totalWidth) / (wordWidths.Count - 1)
            : spaceWidth;
        var offsets = new double[wordWidths.Count];
        for (var index = 1; index < offsets.Length; index++)
            offsets[index] = offsets[index - 1] + wordWidths[index - 1] + gap;
        return offsets;
    }

    public static double VerticalBlockTop(double cellTop, double cellHeight, double padding,
        double blockHeight, TableVerticalAlignment alignment)
    {
        if (!double.IsFinite(cellTop) || !double.IsFinite(cellHeight) || !double.IsFinite(padding) || !double.IsFinite(blockHeight) ||
            cellHeight < 0 || padding < 0 || blockHeight < 0) throw new ArgumentException("Invalid vertical layout dimensions.");
        var extra = Math.Max(0, cellHeight - 2 * padding - blockHeight);
        return alignment switch
        {
            TableVerticalAlignment.Top => cellTop + padding,
            TableVerticalAlignment.Center => cellTop + padding + extra / 2,
            TableVerticalAlignment.Bottom => Math.Max(cellTop + padding, cellTop + cellHeight - padding - blockHeight),
            _ => throw new ArgumentOutOfRangeException(nameof(alignment))
        };
    }

    public static string NormalizeLineBreaks(string? text) => (text ?? "")
        .Replace("\r\n", "\n").Replace('\r', '\n').Replace('\v', '\n');

    public static IReadOnlyList<string> SplitParagraphs(string? text) => NormalizeLineBreaks(text).Split('\n');

    // Revit TextNote accepts carriage-return paragraph breaks and vertical-tab
    // soft line breaks, but rejects a literal LF. An editor Enter is a soft line
    // break here; preserve an explicitly supplied vertical tab as well.
    public static string TextNoteLineBreaks(string? text) => (text ?? "")
        .Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\v");

    public static IReadOnlyList<string> Words(string paragraph) => paragraph
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
