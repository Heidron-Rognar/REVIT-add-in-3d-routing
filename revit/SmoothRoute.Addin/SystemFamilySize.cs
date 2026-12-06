namespace SmoothRoute;

public enum SystemSizeShape { Round, Rectangular, Oval }
public readonly record struct SystemPortSize(SystemSizeShape Shape, double A, double B = 0);

public static class SystemFamilySize
{
    public const string Unknown = "Not available";
    // Numeric sizes, not family/type-name parsing or localized formatted parameters.
    // A signature represents the COMPLETE set of physical connector profiles, so a
    // reducer is never silently classified as an ordinary single-diameter fitting.
    public static string Format(IEnumerable<SystemPortSize> dimensions)
    {
        var ports = dimensions.ToArray();
        if (ports.Length == 0 || ports.Any(p => !Enum.IsDefined(p.Shape) || !double.IsFinite(p.A) || p.A <= 0 ||
            (p.Shape != SystemSizeShape.Round && (!double.IsFinite(p.B) || p.B <= 0)))) return Unknown;
        var normalized = ports.Select(p => new SystemPortSize(p.Shape, Math.Round(p.A, 3, MidpointRounding.AwayFromZero),
                p.Shape == SystemSizeShape.Round ? 0 : Math.Round(p.B, 3, MidpointRounding.AwayFromZero)))
            .Distinct().OrderBy(p => p.Shape).ThenBy(p => p.A).ThenBy(p => p.B).ToArray();
        if (normalized.Any(p => p.A <= 0 || (p.Shape != SystemSizeShape.Round && p.B <= 0))) return Unknown;
        return string.Join(" / ", normalized.Select(p => p.Shape switch
        {
            SystemSizeShape.Round => FormattableString.Invariant($"Ø {p.A:0.###} mm"),
            SystemSizeShape.Rectangular => FormattableString.Invariant($"RECT {p.A:0.###} × {p.B:0.###} mm"),
            _ => FormattableString.Invariant($"OVAL {p.A:0.###} × {p.B:0.###} mm")
        }));
    }
}
