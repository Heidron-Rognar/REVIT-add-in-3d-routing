namespace SmoothRoute;

// Orthographic world/screen conversion and broken-line helpers, independent of Revit/WPF.
public static class NearbySnapGeometry
{
    public static bool TryToScreen(RoutePoint point, ScreenBounds bounds, RoutePoint lowerLeft, RoutePoint upperRight,
        RoutePoint right, RoutePoint up, out ScreenPosition screen)
    {
        screen = default;
        var span = ViewportGeometry.Subtract(upperRight, lowerLeft);
        var width = ViewportGeometry.Dot(span, right); var height = ViewportGeometry.Dot(span, up);
        if (bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top || Math.Abs(width) < 1e-9 || Math.Abs(height) < 1e-9) return false;
        var delta = ViewportGeometry.Subtract(point, lowerLeft);
        var x = bounds.Left + ViewportGeometry.Dot(delta, right) / width * (bounds.Right - bounds.Left);
        var y = bounds.Bottom - ViewportGeometry.Dot(delta, up) / height * (bounds.Bottom - bounds.Top);
        if (!double.IsFinite(x) || !double.IsFinite(y)) return false;
        screen = new(x, y); return true;
    }

    public static double PixelDistance(ScreenPosition a, ScreenPosition b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    public static bool WithinReach(RoutePoint cursor, RoutePoint target, double reachMm)
    {
        var gap = RouteGeometry.Distance(cursor, target);
        return double.IsFinite(gap) && double.IsFinite(reachMm) && reachMm > 0 && gap <= reachMm;
    }

    public static IReadOnlyList<PreviewLine> Dashed(RoutePoint start, RoutePoint end, double dashMm, PreviewInk ink)
    {
        var length = RouteGeometry.Distance(start, end);
        if (!double.IsFinite(length) || !double.IsFinite(dashMm) || dashMm <= 0) throw new ArgumentException("Broken-line guides need finite geometry and a positive dash length.");
        if (length < 1e-8) return Array.Empty<PreviewLine>();
        // Bounded line count even on long mains. Half each period is a gap.
        var periods = (int)Math.Clamp(Math.Ceiling(length / (2 * dashMm)), 1, 80);
        var delta = ViewportGeometry.Subtract(end, start);
        var lines = new List<PreviewLine>(periods);
        for (var i = 0; i < periods; i++)
            lines.Add(new(ViewportGeometry.Add(start, ViewportGeometry.Scale(delta, (double)i / periods)),
                ViewportGeometry.Add(start, ViewportGeometry.Scale(delta, (i + 0.5) / periods)), ink));
        return lines;
    }
}
