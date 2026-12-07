namespace SmoothRoute;

// Pure frame math. Rectangular width must follow bends; matching only W/H numbers is not
// sufficient. Transport the width axis by the smallest rotation between route tangents.
public static class DuctGeometry
{
    private static RoutePoint Cross(RoutePoint a, RoutePoint b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    private static RoutePoint Unit(RoutePoint v)
    {
        var length = RouteGeometry.Distance(new RoutePoint(0, 0, 0), v);
        if (!double.IsFinite(length) || length <= 1e-12) throw new ArgumentException("Duct frame vectors must be finite and nonzero.");
        return ViewportGeometry.Scale(v, 1 / length);
    }
    // Fitting families may label the same physical opening with W/H swapped
    // and their local X/Y axes exchanged. Never accept swapped numbers alone,
    // or rotate/resize a native duct to accommodate an incompatible fitting.
    public static bool SameRectangularOpening(double widthA, double heightA, RoutePoint xA, RoutePoint yA,
        double widthB, double heightB, RoutePoint xB, RoutePoint yB, double sizeTolerance)
    {
        if (!double.IsFinite(sizeTolerance) || sizeTolerance < 0 ||
            new[] { widthA, heightA, widthB, heightB }.Any(d => !double.IsFinite(d) || d <= 0)) return false;
        try
        {
            xA = Unit(xA); yA = Unit(yA); xB = Unit(xB); yB = Unit(yB);
            if (Math.Abs(ViewportGeometry.Dot(xA, yA)) > 1e-6 || Math.Abs(ViewportGeometry.Dot(xB, yB)) > 1e-6) return false;
            bool Parallel(RoutePoint a, RoutePoint b) => Math.Abs(ViewportGeometry.Dot(a, b)) >= 1 - 1e-6;
            bool Size(double a, double b) => Math.Abs(a - b) <= sizeTolerance;
            return (Size(widthA, widthB) && Size(heightA, heightB) && Parallel(xA, xB) && Parallel(yA, yB)) ||
                (Size(widthA, heightB) && Size(heightA, widthB) && Parallel(xA, yB) && Parallel(yA, xB));
        }
        catch (ArgumentException) { return false; }
    }
    public static StartFittingKind ValidateEndDirection(RoutePoint outward, RoutePoint direction)
    {
        var kind = RouteGeometry.ClassifyStartConnection(outward, direction);
        var dot = ViewportGeometry.Dot(Unit(outward), Unit(direction));
        if (kind == StartFittingKind.Elbow && Math.Abs(dot) > 1e-6 && Math.Abs(dot - Math.Sqrt(0.5)) > 1e-6)
            throw new ArgumentException("Existing duct extensions support straight continuations or 45°/90° turns; no arbitrary-angle transition or reducer.");
        return kind;
    }
    public static RoutePoint TransportWidth(RoutePoint width, RoutePoint oldTangent, RoutePoint newTangent)
    {
        var a = Unit(oldTangent); var b = Unit(newTangent);
        width = Unit(ViewportGeometry.Subtract(width, ViewportGeometry.Scale(a, ViewportGeometry.Dot(width, a))));
        var axis = Cross(a, b); var sine = RouteGeometry.Distance(new RoutePoint(0, 0, 0), axis);
        var cosine = Math.Clamp(ViewportGeometry.Dot(a, b), -1, 1);
        if (sine < 1e-10) return width; // parallel; 180° uses the width itself as rotation axis
        axis = ViewportGeometry.Scale(axis, 1 / sine);
        var rotated = ViewportGeometry.Add(ViewportGeometry.Scale(width, cosine),
            ViewportGeometry.Add(ViewportGeometry.Scale(Cross(axis, width), sine),
                ViewportGeometry.Scale(axis, ViewportGeometry.Dot(axis, width) * (1 - cosine))));
        return Unit(ViewportGeometry.Subtract(rotated, ViewportGeometry.Scale(b, ViewportGeometry.Dot(rotated, b))));
    }
    public static double RollAngle(RoutePoint currentWidth, RoutePoint desiredWidth, RoutePoint tangent)
    {
        var axis = Unit(tangent);
        var a = Unit(ViewportGeometry.Subtract(currentWidth, ViewportGeometry.Scale(axis, ViewportGeometry.Dot(currentWidth, axis))));
        var b = Unit(ViewportGeometry.Subtract(desiredWidth, ViewportGeometry.Scale(axis, ViewportGeometry.Dot(desiredWidth, axis))));
        var angle = Math.Atan2(ViewportGeometry.Dot(axis, Cross(a, b)), ViewportGeometry.Dot(a, b));
        // A rectangular cross-section is invariant under a half turn; do not swap W and H.
        if (angle > Math.PI / 2) angle -= Math.PI;
        if (angle < -Math.PI / 2) angle += Math.PI;
        return angle;
    }
}
