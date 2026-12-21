using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WpfGeometry = System.Windows.Media.Geometry;
using WpfPoint = System.Windows.Point;

namespace SmoothRoute;

internal sealed class TableVectorCellText
{
    public TableVectorCellText(WpfGeometry geometry, double height, bool isEmpty)
    {
        Geometry = geometry; Height = height; IsEmpty = isEmpty;
    }
    public WpfGeometry Geometry { get; }
    public double Height { get; }
    public bool IsEmpty { get; }
}

internal readonly record struct TablePolyline(IReadOnlyList<TablePointData> Points);

// FormattedText supplies font fallback, ligatures and complex-script shaping. WPF
// flattens the resulting glyph outlines; Revit only receives simple line segments.
internal static class TableVectorText
{
    public const double EditorFontSize = TableTextStyle.DefaultFontSize;
    private const double FlatteningTolerance = 0.15; // editor pixels

    public static TableVectorCellText Measure(string? text, double contentWidth,
        TableHorizontalAlignment horizontalAlignment, TableTextStyle? style = null, double fontSize = EditorFontSize)
    {
        if (!double.IsFinite(contentWidth) || contentWidth <= 0)
            throw new ArgumentException("Text needs a positive usable cell width.", nameof(contentWidth));
        if (!double.IsFinite(fontSize) || fontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(fontSize));
        var value = TableLayout.NormalizeLineBreaks(text);
        if (value.Length == 0) return new TableVectorCellText(WpfGeometry.Empty, 0, true);
        var effectiveStyle = style is null || style.IsLegacyDefault ? new TableTextStyle() : style.Clone();
        effectiveStyle.Validate();
        var typeface = new Typeface(new FontFamily(effectiveStyle.FontFamily),
            effectiveStyle.Italic ? FontStyles.Italic : FontStyles.Normal,
            effectiveStyle.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        var brush = new SolidColorBrush(Color.FromRgb((byte)effectiveStyle.Red, (byte)effectiveStyle.Green, (byte)effectiveStyle.Blue));
        var formatted = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, fontSize, brush, 1d)
        {
            // MaxTextWidth enables automatic wrapping for FormattedText.
            MaxTextWidth = contentWidth,
            TextAlignment = horizontalAlignment switch
            {
                TableHorizontalAlignment.Left => TextAlignment.Left,
                TableHorizontalAlignment.Center => TextAlignment.Center,
                TableHorizontalAlignment.Right => TextAlignment.Right,
                TableHorizontalAlignment.Justify => TextAlignment.Justify,
                _ => throw new ArgumentOutOfRangeException(nameof(horizontalAlignment))
            },
            LineHeight = fontSize * 1.25
        };
        var height = double.IsFinite(formatted.Height) ? Math.Max(0, formatted.Height) : fontSize * 1.25;
        var geometry = formatted.BuildGeometry(new WpfPoint(0, 0));
        return new TableVectorCellText(geometry, height, geometry.IsEmpty());
    }

    public static IReadOnlyList<TablePolyline> Flatten(WpfGeometry geometry)
    {
        var flattened = geometry.GetFlattenedPathGeometry(FlatteningTolerance, ToleranceType.Absolute);
        var result = new List<TablePolyline>();
        foreach (var figure in flattened.Figures)
        {
            var points = new List<TablePointData> { Point(figure.StartPoint) };
            var current = figure.StartPoint;
            foreach (var segment in figure.Segments)
            {
                switch (segment)
                {
                    case LineSegment line:
                        current = line.Point;
                        points.Add(Point(current));
                        break;
                    case PolyLineSegment polyline:
                        foreach (var point in polyline.Points) { current = point; points.Add(Point(current)); }
                        break;
                    default:
                        throw new InvalidOperationException($"Unexpected unflattened text segment: {segment.GetType().Name}.");
                }
            }
            if (figure.IsClosed && (Math.Abs(current.X - figure.StartPoint.X) > 1e-8 ||
                Math.Abs(current.Y - figure.StartPoint.Y) > 1e-8)) points.Add(Point(figure.StartPoint));
            if (points.Count >= 2) result.Add(new TablePolyline(points));
        }
        return result;
    }

    private static TablePointData Point(WpfPoint point) => new() { X = point.X, Y = point.Y };
}
