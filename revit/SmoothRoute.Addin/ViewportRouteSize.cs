using System.Globalization;

namespace SmoothRoute;

// One atomic edit, in mm. An absent height means diameter, never a partially
// entered rectangular size. No WPF or Revit types cross the request queue.
internal readonly record struct RouteSizeInput(string First, string? Height = null)
{
    public string Display => Height is null ? "Ø" + First : First + " × " + Height;

    public static RouteSizeInput From(RouteSizeSpec size) => size.IsRound
        ? new(Format(size.DiameterMm))
        : new(Format(size.WidthMm), Format(size.HeightMm));

    public RouteSizeSpec Read(RouteSizeSpec current)
    {
        if (current.IsRound != (Height is null))
            throw new ArgumentException("Size edits cannot change the route profile.");
        // Keep the exact inherited value of a field the user didn't edit, even
        // when the model's feet-to-mm conversion has extra decimal places.
        static double ReadField(string text, double existing, string name)
        {
            var value = ReadDimension(text, name);
            return text == Format(existing) ? existing : value;
        }
        return current.IsRound
            ? RouteSizeSpec.Round(ReadField(First, current.DiameterMm, "Diameter"))
            : RouteSizeSpec.Rectangular(ReadField(First, current.WidthMm, "Width"), ReadField(Height!, current.HeightMm, "Height"));
    }

    public static double ReadDimension(string text, string name)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value) || value < 1 || value > 10000)
            throw new ArgumentException($"{name} must be 1–10000 mm. Use a decimal point, not a comma.");
        return value;
    }

    private static string Format(double mm) => mm.ToString("0.######", CultureInfo.InvariantCulture);
}

// The picked run is immutable. Only the proposed new segments can change size.
// Duct ends and family connectors go straight into the transition (ValidateDirection). A pipe end
// may also turn and a pipe tee branch: Revit's reducing elbow/tee, or a reducer behind it.
internal sealed class OpenEndSizing(RouteSizeSpec original)
{
    public RouteSizeSpec Original { get; } = original;
    public RouteSizeSpec Route { get; private set; } = original;
    public bool RequiresTransition => !SizeTransition.Same(Original, Route);
    public const string StraightOnly = "A size change needs a straight first segment out of the open end. Undo the first turn or keep the source size.";

    public void SetRouteSize(RouteSizeSpec size, bool startsStraight)
    {
        SizeTransition.Validate(size, "route");
        if (size.IsRound != Original.IsRound) throw new ArgumentException("The open end's profile must stay the same.");
        var same = SizeTransition.Same(Original, size);
        if (!same && !startsStraight) throw new ArgumentException(StraightOnly);
        Route = same ? Original : size;
    }

    public void ValidateDirection(StartFittingKind kind)
    {
        if (RequiresTransition && kind != StartFittingKind.Union) throw new ArgumentException(StraightOnly);
    }
}
