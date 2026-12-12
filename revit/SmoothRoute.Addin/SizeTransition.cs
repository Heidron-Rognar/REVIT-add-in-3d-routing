namespace SmoothRoute;

public enum SizeTransitionKind { None, Reducer, DuctTransition }

public readonly record struct RouteSizeSpec(bool IsRound, double DiameterMm, double WidthMm, double HeightMm)
{
    // Non-round ducts still have a schematic circular guide. Never draw it
    // with the unrelated diameter field from the New Route dialog.
    public double GuideDiameterMm => IsRound ? DiameterMm : Math.Max(WidthMm, HeightMm);
    public double AnnotationRadiusMm => IsRound ? DiameterMm / 2 : Math.Sqrt(WidthMm * WidthMm + HeightMm * HeightMm) / 2;

    public static RouteSizeSpec Round(double diameterMm) => new(true, diameterMm, 0, 0);
    public static RouteSizeSpec Rectangular(double widthMm, double heightMm) => new(false, 0, widthMm, heightMm);
}

public readonly record struct SizeTransitionPlan(
    SizeTransitionKind Kind,
    bool Supported,
    string Message,
    RouteSizeSpec RouteSize,
    RouteSizeSpec TargetSize)
{
    public bool Required => Kind != SizeTransitionKind.None;
    public static SizeTransitionPlan None(RouteSizeSpec route, RouteSizeSpec target) =>
        new(SizeTransitionKind.None, true, string.Empty, route, target);
}

// Pure decision logic for reducer/transition planning. No Revit API.
// This does NOT create fittings; it only says whether a size change is representable
// and how it should be described to the user / validated before Create.
public static class SizeTransition
{
    private const double Tol = 0.001;

    public static SizeTransitionPlan Plan(bool isPipe, bool isConduit, RouteSizeSpec route, RouteSizeSpec target)
    {
        Validate(route, nameof(route));
        Validate(target, nameof(target));

        if (Same(route, target))
            return SizeTransitionPlan.None(route, target);

        if (isPipe || isConduit)
        {
            if (!route.IsRound || !target.IsRound)
                return Unsupported(route, target, "Pipe/conduit transitions require round profiles.");
            var label = isPipe ? "Reducer" : "Conduit reducer";
            return new SizeTransitionPlan(
                SizeTransitionKind.Reducer,
                true,
                $"{label} required: Ø{Fmt(route.DiameterMm)} mm -> Ø{Fmt(target.DiameterMm)} mm. " +
                "The route keeps its own size; a reducer/transition fitting is required at the connection.",
                route,
                target);
        }

        // Ducts: support round->round, rect->rect, oval/rect size changes as duct transitions.
        // Round<->rect profile changes are only described as transitions (content/routing preference dependent).
        if (route.IsRound != target.IsRound)
        {
            return new SizeTransitionPlan(
                SizeTransitionKind.DuctTransition,
                true,
                $"Duct transition required: {Describe(route)} -> {Describe(target)}. " +
                "Profile-changing transitions depend on loaded duct transition families/routing preferences.",
                route,
                target);
        }

        return new SizeTransitionPlan(
            SizeTransitionKind.DuctTransition,
            true,
            $"Duct transition required: {Describe(route)} -> {Describe(target)}. " +
            "The route keeps its own size; a duct transition fitting is required at the connection.",
            route,
            target);
    }

    public static string Describe(RouteSizeSpec size) => size.IsRound
        ? $"Ø{Fmt(size.DiameterMm)}"
        : $"{Fmt(size.WidthMm)}x{Fmt(size.HeightMm)}";

    public static bool Same(RouteSizeSpec a, RouteSizeSpec b)
    {
        if (a.IsRound != b.IsRound) return false;
        return a.IsRound
            ? Math.Abs(a.DiameterMm - b.DiameterMm) <= Tol
            : Math.Abs(a.WidthMm - b.WidthMm) <= Tol && Math.Abs(a.HeightMm - b.HeightMm) <= Tol;
    }

    private static SizeTransitionPlan Unsupported(RouteSizeSpec route, RouteSizeSpec target, string reason) =>
        new(SizeTransitionKind.None, false, $"Size transition not supported: {reason}", route, target);

    internal static void Validate(RouteSizeSpec size, string name)
    {
        if (size.IsRound)
        {
            if (!double.IsFinite(size.DiameterMm) || size.DiameterMm <= 0)
                throw new ArgumentException($"Invalid {name} diameter.", name);
            return;
        }
        if (!double.IsFinite(size.WidthMm) || !double.IsFinite(size.HeightMm) || size.WidthMm <= 0 || size.HeightMm <= 0)
            throw new ArgumentException($"Invalid {name} dimensions.", name);
    }

    private static string Fmt(double mm) => mm.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
