namespace SmoothRoute;

// All coordinates and dimensions are mm. These are display snapshots, never stored values.
public sealed record AnnotationMeasure(RoutePoint Start, RoutePoint End, double LevelElevationMm,
    string Size, string Name, double EnvelopeRadiusMm, bool Draft = false)
{
    public RoutePoint Anchor => ViewportGeometry.Scale(ViewportGeometry.Add(Start, End), 0.5);
    public string Text => (string.IsNullOrEmpty(Name) ? "" : Name + "\n") +
        FormattableString.Invariant($"L {RouteGeometry.Distance(Start, End):0.#} MM\n") +
        (Math.Abs(Start.Z - End.Z) < 0.1
            ? FormattableString.Invariant($"CL {Start.Z - LevelElevationMm:+0.#;-0.#;0} MM (LEVEL)\n")
            : FormattableString.Invariant($"CL {Start.Z - LevelElevationMm:+0.#;-0.#;0}/{End.Z - LevelElevationMm:+0.#;-0.#;0} MM (LEVEL)\n")) + Size;
}

public readonly record struct AnnotationCamera(RoutePoint Eye, RoutePoint Right, RoutePoint Up,
    double WidthMm, double HeightMm, double OffsetXmm, double OffsetYmm, double MmPerPixel);

public static class AnnotationGeometry
{
    public const int MaximumVisible = 24;
    public const int MaximumLines = 8000;
    // Small, locally-authored bitmap stroke font. No WPF/font objects or model reads in rendering.
    private static readonly IReadOnlyDictionary<char, string> Font = new Dictionary<char, string>
    {
        ['0']="01110/10001/10011/10101/11001/10001/01110", ['1']="00100/01100/00100/00100/00100/00100/01110",
        ['2']="01110/10001/00001/00010/00100/01000/11111", ['3']="11110/00001/00001/01110/00001/00001/11110",
        ['4']="00010/00110/01010/10010/11111/00010/00010", ['5']="11111/10000/10000/11110/00001/00001/11110",
        ['6']="01110/10000/10000/11110/10001/10001/01110", ['7']="11111/00001/00010/00100/01000/01000/01000",
        ['8']="01110/10001/10001/01110/10001/10001/01110", ['9']="01110/10001/10001/01111/00001/00001/01110",
        ['A']="01110/10001/10001/11111/10001/10001/10001", ['B']="11110/10001/10001/11110/10001/10001/11110",
        ['C']="01111/10000/10000/10000/10000/10000/01111", ['D']="11110/10001/10001/10001/10001/10001/11110",
        ['E']="11111/10000/10000/11110/10000/10000/11111", ['F']="11111/10000/10000/11110/10000/10000/10000",
        ['G']="01111/10000/10000/10111/10001/10001/01111", ['H']="10001/10001/10001/11111/10001/10001/10001",
        ['I']="11111/00100/00100/00100/00100/00100/11111", ['J']="00111/00010/00010/00010/10010/10010/01100",
        ['K']="10001/10010/10100/11000/10100/10010/10001", ['L']="10000/10000/10000/10000/10000/10000/11111",
        ['M']="10001/11011/10101/10101/10001/10001/10001", ['N']="10001/11001/10101/10011/10001/10001/10001",
        ['O']="01110/10001/10001/10001/10001/10001/01110", ['P']="11110/10001/10001/11110/10000/10000/10000",
        ['Q']="01110/10001/10001/10001/10101/10010/01101", ['R']="11110/10001/10001/11110/10100/10010/10001",
        ['S']="01111/10000/10000/01110/00001/00001/11110", ['T']="11111/00100/00100/00100/00100/00100/00100",
        ['U']="10001/10001/10001/10001/10001/10001/01110", ['V']="10001/10001/10001/10001/10001/01010/00100",
        ['W']="10001/10001/10001/10101/10101/10101/01010", ['X']="10001/10001/01010/00100/01010/10001/10001",
        ['Y']="10001/10001/01010/00100/00100/00100/00100", ['Z']="11111/00001/00010/00100/01000/10000/11111",
        ['-']="00000/00000/00000/11111/00000/00000/00000", ['+']="00000/00100/00100/11111/00100/00100/00000",
        ['.']="00000/00000/00000/00000/00000/00110/00110", ['/']="00001/00001/00010/00100/01000/10000/10000",
        ['(']="00010/00100/01000/01000/01000/00100/00010", [')']="01000/00100/00010/00010/00010/00100/01000",
        ['#']="01010/01010/11111/01010/11111/01010/01010", ['?']="01110/10001/00001/00010/00100/00000/00100"
    };
    private static RoutePoint Add(RoutePoint a, RoutePoint b) => ViewportGeometry.Add(a,b);
    private static RoutePoint Scale(RoutePoint a, double s) => ViewportGeometry.Scale(a,s);
    private static double Dot(RoutePoint a, RoutePoint b) => ViewportGeometry.Dot(a,b);

    public static IReadOnlyList<PreviewLine> Build(IReadOnlyList<AnnotationMeasure> labels, AnnotationCamera camera)
    {
        if (!double.IsFinite(camera.MmPerPixel) || camera.MmPerPixel <= 0 || camera.WidthMm <= 0 || camera.HeightMm <= 0)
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
            if (!double.IsFinite(RouteGeometry.Distance(label.Start,label.End)) || !double.IsFinite(label.LevelElevationMm) ||
                !double.IsFinite(label.EnvelopeRadiusMm) || label.EnvelopeRadiusMm < 0) continue;
            var lines = new List<PreviewLine>();
            var ink = label.Draft ? PreviewInk.DimensionDraft : PreviewInk.Dimension;
            var unit = camera.MmPerPixel;
            var tangent = ViewportGeometry.Subtract(label.End,label.Start);
            var dx = Dot(tangent,camera.Right); var dy = Dot(tangent,camera.Up);
            var magnitude = Math.Sqrt(dx*dx+dy*dy);
            var nx = magnitude > 1e-8 ? -dy/magnitude : 1; var ny = magnitude > 1e-8 ? dx/magnitude : 0;
            if (ny < -1e-8 || (Math.Abs(ny)<1e-8 && nx<0)) { nx=-nx; ny=-ny; }
            var normal = Add(Scale(camera.Right,nx),Scale(camera.Up,ny));
            var offset = Scale(normal,label.EnvelopeRadiusMm + 20*unit);
            var a=Add(label.Start,offset); var b=Add(label.End,offset); var mid=Add(label.Anchor,offset);
            void Line(RoutePoint x, RoutePoint y) => lines.Add(new(x,y,ink));
            Line(label.Start,a); Line(label.End,b); Line(a,b);
            var tick=Add(Scale(camera.Right,3*unit),Scale(camera.Up,3*unit));
            Line(Add(a,Scale(tick,-1)),Add(a,tick)); Line(Add(b,Scale(tick,-1)),Add(b,tick));
            var rows=label.Text.ToUpperInvariant().Split('\n');
            var width=rows.Max(r=>r.Length)*12*unit; var height=rows.Length*18*unit;
            var corner=Add(mid,Add(Scale(camera.Right,nx>0.7?8*unit:nx < -0.7?-width-8*unit:-width/2),
                Scale(camera.Up,ny>0.7?height+8*unit:ny < -0.7?-8*unit:height/2)));
            Line(mid,corner);
            for(var row=0;row<rows.Length;row++)
            for(var col=0;col<rows[row].Length;col++)
            {
                var ch=rows[row][col]; if(ch==' ') continue;
                var pixels=Font.TryGetValue(ch,out var glyph)?glyph:Font['?'];
                var bitmap=pixels.Split('/');
                for(var y=0;y<7;y++)
                {
                    var x=0;
                    while(x<5)
                    {
                        if(bitmap[y][x]!='1'){x++;continue;}
                        var start=x; while(x<5 && bitmap[y][x]=='1')x++;
                        RoutePoint P(double xx) => Add(corner,Add(Scale(camera.Right,(col*12+xx*2)*unit),Scale(camera.Up,-(row*18+y*2)*unit)));
                        Line(P(start),P(x-0.2));
                    }
                }
            }
            if(result.Count+lines.Count>MaximumLines) break; // keep whole labels, never partial glyphs
            result.AddRange(lines);
        }
        return result;
    }
}
