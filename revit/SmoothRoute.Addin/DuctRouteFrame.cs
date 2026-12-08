namespace SmoothRoute;

// Revit-free rectangular duct frame snapshot for one connection end or main run:
//   OpenEnd  -> IsBranch = false, TangentOrAxis = connector outward BasisZ, WidthAxis = connector BasisX
//   Branch   -> IsBranch = true,  TangentOrAxis = main centreline direction, WidthAxis = main connector BasisX
public readonly record struct DuctTerminalFrame(
    bool IsRectangular,
    bool IsBranch,
    double WidthMm,
    double HeightMm,
    RoutePoint TangentOrAxis,
    RoutePoint WidthAxis);

// Pure-geometry rectangular duct roll and bend-plane validator for auto-suggested routes.
// Unlike round pipe, an unequal W×H rectangular duct cannot take arbitrary 3D turn sequences
// without rolling 90° onto its edge or bending across a diagonal corner. Filtering candidates
// here before ranking ensures every suggested duct route lands flush on its target fitting.
public static class DuctRouteFrame
{
    private const double AxisTolerance = 1e-4;
    private const double SizeToleranceMm = 0.5;

    public static bool IsCompatible(DuctTerminalFrame? start, DuctTerminalFrame? end, IReadOnlyList<RoutePoint> points)
    {
        if (points is null || points.Count < 2) return false;
        var hasRectStart = start is { IsRectangular: true };
        var hasRectEnd = end is { IsRectangular: true };
        if (!hasRectStart && !hasRectEnd) return true;

        var dirs = new List<RoutePoint>(points.Count - 1);
        for (var i = 1; i < points.Count; i++)
        {
            var delta = ViewportGeometry.Subtract(points[i], points[i - 1]);
            var len = RouteGeometry.Distance(new RoutePoint(0, 0, 0), delta);
            if (!double.IsFinite(len) || len <= 1e-6) return false;
            dirs.Add(ViewportGeometry.Scale(delta, 1 / len));
        }

        RoutePoint? trackedWidth = null;
        double routeWidthMm = 0, routeHeightMm = 0;

        if (start is { IsRectangular: true } sf)
        {
            if (sf.WidthMm <= 0 || sf.HeightMm <= 0) return false;
            if (!TryFrame(sf.TangentOrAxis, sf.WidthAxis, out var sTan, out var sWidth, out var sHeight))
                return false;

            if (sf.IsBranch)
            {
                // A rectangular tee branch must leave perpendicular to the main and flush with
                // one of its four flat faces (±width or ±height), never off a corner edge.
                if (Math.Abs(ViewportGeometry.Dot(dirs[0], sTan)) > AxisTolerance) return false;
                if (!AlignedWithEither(dirs[0], sWidth, sHeight)) return false;
            }
            else if (ViewportGeometry.Dot(dirs[0], sTan) < 1 - AxisTolerance)
            {
                // An elbow right at an open rectangular duct end must bend around width or height.
                if (!TryBendAxis(sTan, dirs[0], out var bendAxis) || !AlignedWithEither(bendAxis, sWidth, sHeight))
                    return false;
            }

            trackedWidth = DuctGeometry.TransportWidth(sWidth, sTan, dirs[0]);
            routeWidthMm = sf.WidthMm;
            routeHeightMm = sf.HeightMm;

            for (var i = 1; i < dirs.Count; i++)
            {
                var currentWidth = OrthogonalUnit(trackedWidth.Value, dirs[i - 1]);
                var currentHeight = Cross(dirs[i - 1], currentWidth);
                if (TryBendAxis(dirs[i - 1], dirs[i], out var bendAxis) &&
                    !AlignedWithEither(bendAxis, currentWidth, currentHeight))
                    return false;
                trackedWidth = DuctGeometry.TransportWidth(currentWidth, dirs[i - 1], dirs[i]);
            }
        }

        if (end is { IsRectangular: true } ef)
        {
            if (ef.WidthMm <= 0 || ef.HeightMm <= 0) return false;
            if (!TryFrame(ef.TangentOrAxis, ef.WidthAxis, out var eTan, out var eWidth, out var eHeight))
                return false;

            var lastDir = dirs[^1];
            if (ef.IsBranch)
            {
                if (Math.Abs(ViewportGeometry.Dot(lastDir, eTan)) > AxisTolerance) return false;
                if (!AlignedWithEither(lastDir, eWidth, eHeight)) return false;
                if (trackedWidth is { } width)
                {
                    var normWidth = OrthogonalUnit(width, lastDir);
                    var normHeight = Cross(lastDir, normWidth);
                    var expectedWidth = OrthogonalUnit(DuctGeometry.TransportWidth(eWidth, eTan, lastDir), lastDir);
                    var expectedHeight = Cross(lastDir, expectedWidth);
                    if (!SameOpening(routeWidthMm, routeHeightMm, normWidth, normHeight,
                            ef.WidthMm, ef.HeightMm, expectedWidth, expectedHeight))
                        return false;
                }
            }
            else
            {
                var inward = ViewportGeometry.Scale(eTan, -1);
                var finalWidth = trackedWidth;
                if (ViewportGeometry.Dot(lastDir, inward) < 1 - AxisTolerance)
                {
                    if (!TryBendAxis(lastDir, inward, out var bendAxis) || !AlignedWithEither(bendAxis, eWidth, eHeight))
                        return false;
                    if (finalWidth is { } w0)
                    {
                        var curW = OrthogonalUnit(w0, lastDir);
                        var curH = Cross(lastDir, curW);
                        if (!AlignedWithEither(bendAxis, curW, curH)) return false;
                        finalWidth = DuctGeometry.TransportWidth(curW, lastDir, inward);
                    }
                }
                if (finalWidth is { } width)
                {
                    var normWidth = OrthogonalUnit(width, inward);
                    var normHeight = Cross(inward, normWidth);
                    if (!SameOpening(routeWidthMm, routeHeightMm, normWidth, normHeight,
                            ef.WidthMm, ef.HeightMm, eWidth, eHeight))
                        return false;
                }
            }
        }

        return true;
    }

    private static bool SameOpening(double wA, double hA, RoutePoint xA, RoutePoint yA,
        double wB, double hB, RoutePoint xB, RoutePoint yB)
    {
        bool Parallel(RoutePoint a, RoutePoint b) => Math.Abs(ViewportGeometry.Dot(a, b)) >= 1 - AxisTolerance;
        bool Size(double a, double b) => Math.Abs(a - b) <= SizeToleranceMm;
        return (Size(wA, wB) && Size(hA, hB) && Parallel(xA, xB) && Parallel(yA, yB)) ||
               (Size(wA, hB) && Size(hA, wB) && Parallel(xA, yB) && Parallel(yA, xB));
    }

    private static bool AlignedWithEither(RoutePoint v, RoutePoint axisA, RoutePoint axisB) =>
        Math.Abs(ViewportGeometry.Dot(v, axisA)) >= 1 - AxisTolerance ||
        Math.Abs(ViewportGeometry.Dot(v, axisB)) >= 1 - AxisTolerance;

    private static bool TryBendAxis(RoutePoint from, RoutePoint to, out RoutePoint axis)
    {
        var cross = Cross(from, to);
        var len = RouteGeometry.Distance(new RoutePoint(0, 0, 0), cross);
        if (len <= 1e-6) { axis = default; return false; }
        axis = ViewportGeometry.Scale(cross, 1 / len);
        return true;
    }

    private static bool TryFrame(RoutePoint tangent, RoutePoint widthAxis,
        out RoutePoint unitTangent, out RoutePoint unitWidth, out RoutePoint unitHeight)
    {
        unitTangent = unitWidth = unitHeight = default;
        var tLen = RouteGeometry.Distance(new RoutePoint(0, 0, 0), tangent);
        if (!double.IsFinite(tLen) || tLen <= 1e-9) return false;
        unitTangent = ViewportGeometry.Scale(tangent, 1 / tLen);
        var projected = ViewportGeometry.Subtract(widthAxis, ViewportGeometry.Scale(unitTangent, ViewportGeometry.Dot(widthAxis, unitTangent)));
        var wLen = RouteGeometry.Distance(new RoutePoint(0, 0, 0), projected);
        if (!double.IsFinite(wLen) || wLen <= 1e-9) return false;
        unitWidth = ViewportGeometry.Scale(projected, 1 / wLen);
        unitHeight = Cross(unitTangent, unitWidth);
        return true;
    }

    private static RoutePoint OrthogonalUnit(RoutePoint v, RoutePoint tangent)
    {
        var projected = ViewportGeometry.Subtract(v, ViewportGeometry.Scale(tangent, ViewportGeometry.Dot(v, tangent)));
        var len = RouteGeometry.Distance(new RoutePoint(0, 0, 0), projected);
        return len > 1e-9 ? ViewportGeometry.Scale(projected, 1 / len) : v;
    }

    private static RoutePoint Cross(RoutePoint a, RoutePoint b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}
