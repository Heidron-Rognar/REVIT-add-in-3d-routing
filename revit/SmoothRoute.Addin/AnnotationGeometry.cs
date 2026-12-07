namespace SmoothRoute;

// All coordinates and dimensions are mm. Only element membership is persisted.
public sealed record AnnotationMeasure(RoutePoint Start, RoutePoint End, double EnvelopeRadiusMm, bool Draft = false)
{
    public RoutePoint Anchor => ViewportGeometry.Scale(ViewportGeometry.Add(Start, End), 0.5);
    public string Text => FormattableString.Invariant($"{RouteGeometry.Distance(Start, End):0.#} MM");
}

public readonly record struct AnnotationCamera(RoutePoint Eye, RoutePoint Right, RoutePoint Up,
    double WidthMm, double HeightMm, double OffsetXmm, double OffsetYmm, double MmPerPixel);

public static class AnnotationGeometry
{
    public const int MaximumVisible = 24;
    public const int MaximumLines = 8000;
    // Locally-authored continuous vector strokes, not the old dotted bitmap rows.
    // Each path joins its vertices without gaps. No font/WPF objects in rendering.
    private static (double X, double Y)[] Stroke(params (double X, double Y)[] points) => points;
    private static (double X, double Y)[][] Glyph(params (double X, double Y)[][] paths) => paths;
    private static readonly IReadOnlyDictionary<char, (double X, double Y)[][]> Font =
        new Dictionary<char, (double X, double Y)[][]>
        {
            ['0'] = Glyph(Stroke((0,0),(4,0),(4,7),(0,7),(0,0))),
            ['1'] = Glyph(Stroke((1,1),(2,0),(2,7)), Stroke((0,7),(4,7))),
            ['2'] = Glyph(Stroke((0,0),(4,0),(4,3),(0,7),(4,7))),
            ['3'] = Glyph(Stroke((0,0),(4,0),(4,7),(0,7)), Stroke((1,3.5),(4,3.5))),
            ['4'] = Glyph(Stroke((0,0),(0,3.5),(4,3.5)), Stroke((4,0),(4,7))),
            ['5'] = Glyph(Stroke((4,0),(0,0),(0,3.5),(4,3.5),(4,7),(0,7))),
            ['6'] = Glyph(Stroke((4,0),(0,0),(0,7),(4,7),(4,3.5),(0,3.5))),
            ['7'] = Glyph(Stroke((0,0),(4,0),(1,7))),
            ['8'] = Glyph(Stroke((0,3.5),(0,0),(4,0),(4,7),(0,7),(0,3.5),(4,3.5))),
            ['9'] = Glyph(Stroke((4,3.5),(0,3.5),(0,0),(4,0),(4,7),(0,7))),
            ['.'] = Glyph(Stroke((1.5,7),(2.5,7))),
            ['M'] = Glyph(Stroke((0,7),(0,0),(2,3),(4,0),(4,7)))
        };
    private static RoutePoint Add(RoutePoint a, RoutePoint b) => ViewportGeometry.Add(a,b);
    private static RoutePoint Scale(RoutePoint a, double s) => ViewportGeometry.Scale(a,s);
    private static double Dot(RoutePoint a, RoutePoint b) => ViewportGeometry.Dot(a,b);

    public static IReadOnlyList<PreviewLine> Build(IReadOnlyList<AnnotationMeasure> labels, AnnotationCamera camera)
    {
        if (!double.IsFinite(camera.MmPerPixel) || camera.MmPerPixel <= 0 ||
            !double.IsFinite(camera.WidthMm) || !double.IsFinite(camera.HeightMm) || camera.WidthMm <= 0 || camera.HeightMm <= 0)
            return Array.Empty<PreviewLine>();
        (double X, double Y) Screen(AnnotationMeasure label)
        {
            var delta = ViewportGeometry.Subtract(label.Anchor, camera.Eye);
            return (Dot(delta,camera.Right)-camera.OffsetXmm, Dot(delta,camera.Up)-camera.OffsetYmm);
        }
        var nearby = labels.Select(label => (Label:label, Position:Screen(label)))
            .Where(x => double.IsFinite(x.Position.X) && double.IsFinite(x.Position.Y) &&
                Math.Abs(x.Position.X) <= camera.WidthMm * 0.55 && Math.Abs(x.Position.Y) <= camera.HeightMm * 0.55)
            .OrderBy(x => x.Position.X*x.Position.X+x.Position.Y*x.Position.Y).Take(MaximumVisible);
        var result = new List<PreviewLine>();
        foreach (var entry in nearby)
        {
            var label = entry.Label;
            if (!double.IsFinite(RouteGeometry.Distance(label.Start,label.End)) ||
                !double.IsFinite(label.EnvelopeRadiusMm) || label.EnvelopeRadiusMm < 0) continue;
            var lines = new List<PreviewLine>();
            var ink = label.Draft ? PreviewInk.DimensionDraft : PreviewInk.Dimension;
            var textInk = label.Draft ? PreviewInk.DimensionDraftText : PreviewInk.DimensionText;
            var unit = camera.MmPerPixel;
            var tangent = ViewportGeometry.Subtract(label.End,label.Start);
            var dx = Dot(tangent,camera.Right); var dy = Dot(tangent,camera.Up);
            var magnitude = Math.Sqrt(dx*dx+dy*dy);
            var nx = magnitude > 1e-8 ? -dy/magnitude : 1; var ny = magnitude > 1e-8 ? dx/magnitude : 0;
            if (ny < -1e-8 || (Math.Abs(ny)<1e-8 && nx<0)) { nx=-nx; ny=-ny; }
            var normal = Add(Scale(camera.Right,nx),Scale(camera.Up,ny));
            var offset = Scale(normal,label.EnvelopeRadiusMm + 6*unit);
            void Line(RoutePoint x, RoutePoint y) => lines.Add(new(x,y,ink));
            // Exactly one solid dimension baseline. No leader, extension lines or ticks.
            Line(Add(label.Start,offset),Add(label.End,offset));
            var text = label.Text;
            var width = ((text.Length-1)*6+4)*2*unit; var height = 14*unit;
            var clearance = 4*unit + Math.Abs(nx)*width/2 + Math.Abs(ny)*height/2;
            var center = Add(Add(label.Anchor,offset),Scale(normal,clearance));
            var corner = Add(center,Add(Scale(camera.Right,-width/2),Scale(camera.Up,height/2)));
            for(var col=0;col<text.Length;col++)
            {
                if(!Font.TryGetValue(text[col],out var paths)) continue; // spaces have no strokes
                RoutePoint P((double X,double Y) p) => Add(corner,Add(
                    Scale(camera.Right,(col*12+p.X*2)*unit),Scale(camera.Up,-p.Y*2*unit)));
                foreach(var path in paths)
                    for(var i=1;i<path.Length;i++) lines.Add(new(P(path[i-1]),P(path[i]),textInk));
            }
            if(result.Count+lines.Count>MaximumLines) break; // whole labels only
            result.AddRange(lines);
        }
        return result;
    }
}
