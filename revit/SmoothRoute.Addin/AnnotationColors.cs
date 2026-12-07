namespace SmoothRoute;

// Display-only, Revit/WPF-independent palette. No color is written to MEP elements.
public enum AnnotationTextColor { Default, White, Black, Yellow, Cyan, Green, Orange, Red, Blue, Magenta }
public readonly record struct AnnotationRgb(byte R, byte G, byte B);

public static class AnnotationColors
{
    public static IReadOnlyList<AnnotationTextColor> All { get; } = Array.AsReadOnly(Enum.GetValues<AnnotationTextColor>());
    public static string Label(AnnotationTextColor color) => color switch
    {
        AnnotationTextColor.Default => "Default · pale blue / gold cursor",
        AnnotationTextColor.White => "White", AnnotationTextColor.Black => "Black",
        AnnotationTextColor.Yellow => "Yellow", AnnotationTextColor.Cyan => "Cyan",
        AnnotationTextColor.Green => "Green", AnnotationTextColor.Orange => "Orange",
        AnnotationTextColor.Red => "Red", AnnotationTextColor.Blue => "Blue",
        AnnotationTextColor.Magenta => "Magenta", _ => throw new ArgumentException("Unknown dimension text color.")
    };
    public static AnnotationRgb Resolve(AnnotationTextColor color, bool draft = false) => color switch
    {
        AnnotationTextColor.Default => draft ? new(255, 219, 135) : new(230, 240, 255),
        AnnotationTextColor.White => new(255, 255, 255), AnnotationTextColor.Black => new(0, 0, 0),
        AnnotationTextColor.Yellow => new(255, 235, 59), AnnotationTextColor.Cyan => new(0, 229, 255),
        AnnotationTextColor.Green => new(80, 230, 120), AnnotationTextColor.Orange => new(255, 152, 48),
        AnnotationTextColor.Red => new(255, 80, 80), AnnotationTextColor.Blue => new(75, 145, 255),
        AnnotationTextColor.Magenta => new(255, 100, 230), _ => throw new ArgumentException("Unknown dimension text color.")
    };
}
