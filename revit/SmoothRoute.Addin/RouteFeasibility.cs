namespace SmoothRoute;

public enum RoutePreviewSeverity
{
    Ok = 0,
    SoftWarning = 1,
    HardBlock = 2
}

public enum RouteStartKind
{
    Standalone = 0,
    ExtendableOpenEnd = 1,
    BranchTeeOrTap = 2,
    FamilyConnector = 3
}

public enum RouteEndKind
{
    None = 0,
    OpenEnd = 1,
    BranchTeeOrTap = 2,
    FamilyConnector = 3
}

public sealed record RouteFeasibilityContext(
    string CategoryName,
    bool IsPipe,
    bool IsConduit,
    bool IsRectangularDuct,
    double DiameterMm,
    double WidthMm,
    double HeightMm,
    double MinimumCurveMm,
    bool HasElbowRule = true,
    bool HasUnionRule = true,
    bool HasSourceJunctionRule = true,
    RouteStartKind StartKind = RouteStartKind.Standalone,
    RoutePoint? StartOutward = null,
    DuctTerminalFrame? StartDuctFrame = null,
    RouteEndKind EndKind = RouteEndKind.None,
    RoutePoint? EndOutward = null,
    bool EndHasElbowRule = true,
    bool EndHasUnionRule = true,
    bool EndHasJunctionRule = true,
    DuctTerminalFrame? EndDuctFrame = null,
    string? EndSizeTransitionMessage = null,
    bool StartNeedsTransition = false,
    // Above zero when a changed size may also start at a tee or a turn, with the reducer behind it: the
    // first-leg length that leaves room for a separate one. Zero means it has to start straight.
    double StartReducerLegMm = 0);

public readonly record struct RouteFeasibilityResult(
    RoutePreviewSeverity Severity,
    string Message,
    IReadOnlyList<int> FlaggedSegments)
{
    public static RouteFeasibilityResult Ok { get; } = new(RoutePreviewSeverity.Ok, string.Empty, Array.Empty<int>());
}

// Carries the exact 3D model coordinate (in mm) where Revit rejected a fitting or segment during
// Create, so the 3D preview can highlight the failing corner and adjacent legs in red.
public sealed class RouteBuildException : InvalidOperationException
{
    public RoutePoint? FailedPointMm { get; }

    public RouteBuildException(string message, RoutePoint? failedPointMm = null, Exception? innerException = null)
        : base(message, innerException)
    {
        FailedPointMm = failedPointMm;
    }
}

// Pure, zero-Revit-API live feasibility check for 3D routing:
//   - HardBlock: guaranteed Revit failure (hairpin >95° bends, missing elbow/union/tee family,
//     rectangular duct corner twist or 90°-rolled target). Colors bright red and blocks clicks.
//   - SoftWarning: likely fitting failure with standard families (tight leg between fittings or
//     non-standard off-angle bend), while still allowing clicks for compact/parametric families.
public static class RouteFeasibility
{
    public const double MaxStandardBendDegrees = 95.0;
    private const double StraightAngleDegrees = 0.5;
    private const double StandardAngleToleranceDegrees = 2.0;

    private static readonly double[] PipeDuctAngles = { 22.5, 45.0, 60.0, 90.0 };
    private static readonly double[] ConduitAngles = { 11.25, 15.0, 22.5, 30.0, 45.0, 60.0, 90.0 };

    // Evaluates a route using the size recorded for each original segment.
    // This overload preserves the existing uniform-size API for callers
    // that do not track individual leg sizes.
    public static RouteFeasibilityResult Evaluate(
        IReadOnlyList<RoutePoint> points,
        IReadOnlyList<RouteSizeSpec> sizes,
        RouteFeasibilityContext ctx)
    {
        if (points is null)
            throw new ArgumentNullException(nameof(points));

        if (sizes is null)
            throw new ArgumentNullException(nameof(sizes));

        if (sizes.Count != points.Count - 1)
            throw new ArgumentException(
                "A size is required for each route segment.",
                nameof(sizes));

        for (var i = 0; i < sizes.Count; i++)
        {
            SizeTransition.Validate(sizes[i], $"sizes[{i}]");

            if ((ctx.IsPipe || ctx.IsConduit) && !sizes[i].IsRound)
                throw new ArgumentException(
                    "Pipe and conduit segments require round profiles.",
                    nameof(sizes));
        }

        // Preserve existing behavior when all segment sizes match.
        // This also provides a safe compatibility baseline.
        if (sizes.Count > 0 &&
            sizes.All(size => SizeTransition.Same(size, sizes[0])))
        {
            var first = sizes[0];

            var uniformContext = ctx with
            {
                DiameterMm = first.IsRound ? first.DiameterMm : 0,
                WidthMm = first.IsRound ? 0 : first.WidthMm,
                HeightMm = first.IsRound ? 0 : first.HeightMm
            };

            return Evaluate(points, uniformContext);
        }

        return EvaluateCore(points, sizes, ctx);
    }
    public static RouteFeasibilityResult Evaluate(IReadOnlyList<RoutePoint> points, RouteFeasibilityContext ctx)
    {
        return EvaluateCore(points, null, ctx);
    }

    private static RouteFeasibilityResult EvaluateCore(
        IReadOnlyList<RoutePoint> points,
        IReadOnlyList<RouteSizeSpec>? sizes,
        RouteFeasibilityContext ctx)
    {
        if (points is null || points.Count < 2)
            return RouteFeasibilityResult.Ok;

        if (!TryNormalizeWithSpans(
    points,
    ctx.MinimumCurveMm,
    sizes,
    out var normPoints,
    out var spans,
    out var normError))

            return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock, normError, new[] { points.Count - 2 });

        var segCount = normPoints.Count - 1;
        var dirs = new RoutePoint[segCount];
        var lengths = new double[segCount];
        for (var i = 0; i < segCount; i++)
        {
            var delta = ViewportGeometry.Subtract(normPoints[i + 1], normPoints[i]);
            lengths[i] = RouteGeometry.Distance(new RoutePoint(0, 0, 0), delta);
            dirs[i] = ViewportGeometry.Scale(delta, 1.0 / lengths[i]);
        }

        // 1. Mid-run source tee/tap without junction content
        if (ctx.StartKind == RouteStartKind.BranchTeeOrTap && !ctx.HasSourceJunctionRule)
        {
            var msg = ctx.IsConduit
                ? "This conduit type has no Tee family assigned — Revit cannot create a mid-run conduit tee."
                : $"This {ctx.CategoryName} type has no tee/tap junction rule in Routing Preferences — Revit cannot branch here.";
            return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock, msg, ExpandSpan(spans[0]));
        }

        // 2. Open-end source angle & fitting availability
        var startStraight = false;
        var startBendDeg = 0.0;
        var extendSource = false;
        if (ctx.StartKind == RouteStartKind.ExtendableOpenEnd && ctx.StartOutward is { } sOutRaw)
        {
            var sOut = ViewportGeometry.Unit(sOutRaw);
            startBendDeg = AngleDegrees(sOut, dirs[0]);
            startStraight = startBendDeg <= StraightAngleDegrees;
            if (ctx.StartNeedsTransition && ViewportGeometry.Dot(sOut, dirs[0]) <= 1 - 1e-8 && (startStraight || ctx.StartReducerLegMm <= 0))
                return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock, OpenEndSizing.StraightOnly, ExpandSpan(spans[0]));
            extendSource = startStraight && !ctx.StartNeedsTransition && (ctx.EndKind == RouteEndKind.None || segCount >= 2);

            if (startStraight && !extendSource && !ctx.StartNeedsTransition && !ctx.HasUnionRule)
            {
                var msg = ctx.IsConduit
                    ? "This conduit type has no Union/Coupling — Revit cannot join two collinear conduit ends straight-on."
                    : $"This {ctx.CategoryName} type has no union rule in Routing Preferences — turn with an elbow or add a union family.";
                return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock, msg, ExpandSpan(spans[0]));
            }
            if (!startStraight)
            {
                if (startBendDeg > MaxStandardBendDegrees)
                {
                    return new RouteFeasibilityResult(
                        RoutePreviewSeverity.HardBlock,
                        $"Revit cannot turn {startBendDeg:0}° backward at an open {ctx.CategoryName} end (max elbow turn is 90°). Extend outward or turn ≤ 90°.",
                        ExpandSpan(spans[0]));
                }
                if (!ctx.HasElbowRule)
                {
                    var msg = ctx.IsConduit
                        ? "This conduit type has no Bend (elbow) family assigned — extend straight or assign a Bend in Type Properties."
                        : $"This {ctx.CategoryName} type has no elbow rule in Routing Preferences — extend straight or assign an elbow family.";
                    return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock, msg, ExpandSpan(spans[0]));
                }
            }
        }

        // 3. Interior bends: acute hairpin (>95°) or missing elbow content
        var interiorBends = new double[Math.Max(0, segCount - 1)];
        for (var i = 0; i < segCount - 1; i++)
        {
            var bend = AngleDegrees(dirs[i], dirs[i + 1]);
            interiorBends[i] = bend;
            if (bend > MaxStandardBendDegrees)
            {
                return new RouteFeasibilityResult(
                    RoutePreviewSeverity.HardBlock,
                    $"Revit cannot create a {bend:0}° acute hairpin elbow (max elbow bend is 90°). Add an intermediate 90° leg instead.",
                    ExpandSpans(spans[i], spans[i + 1]));
            }
            if (!ctx.HasElbowRule)
            {
                var msg = ctx.IsConduit
                    ? "This conduit type has no Bend (elbow) family assigned, so Revit cannot create turns."
                    : $"This {ctx.CategoryName} type has no elbow rule in Routing Preferences, so Revit cannot create turns.";
                return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock, msg, ExpandSpan(spans[i + 1]));
            }
        }

        // 4. Rectangular duct twist / cross-section roll check
        if (ctx.IsRectangularDuct &&
            (ctx.StartDuctFrame is { IsRectangular: true } || ctx.EndDuctFrame is { IsRectangular: true }) &&
            !DuctRouteFrame.IsCompatible(ctx.StartDuctFrame, ctx.EndDuctFrame, normPoints))
        {
            var badSeg = segCount - 1;
            for (var prefixEnd = 1; prefixEnd <= segCount; prefixEnd++)
            {
                var prefix = normPoints.Take(prefixEnd + 1).ToList();
                var endFrame = prefixEnd == segCount ? ctx.EndDuctFrame : null;
                if (!DuctRouteFrame.IsCompatible(ctx.StartDuctFrame, endFrame, prefix))
                {
                    badSeg = prefixEnd - 1;
                    break;
                }
            }
            return new RouteFeasibilityResult(
                RoutePreviewSeverity.HardBlock,
                "Rectangular duct cannot bend across its diagonal corner or land rotated 90° onto its edge. Bend flat along the duct's width or height face.",
                ExpandSpan(spans[badSeg]));
        }

        // 5. Destination angle & fitting availability
        var endStraight = false;
        var endBendDeg = 0.0;
        if (ctx.EndKind == RouteEndKind.BranchTeeOrTap && !ctx.EndHasJunctionRule)
        {
            var msg = ctx.IsConduit
                ? "The destination conduit type has no Tee family assigned, so Create will fail."
                : $"The destination {ctx.CategoryName} type has no tee/tap junction rule in Routing Preferences.";
            return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock, msg, ExpandSpan(spans[segCount - 1]));
        }
        if (ctx.EndKind == RouteEndKind.OpenEnd && ctx.EndOutward is { } eOutRaw)
        {
            var inward = ViewportGeometry.Scale(ViewportGeometry.Unit(eOutRaw), -1);
            endBendDeg = AngleDegrees(dirs[segCount - 1], inward);
            endStraight = endBendDeg <= StraightAngleDegrees;
            if (ctx.EndSizeTransitionMessage is { Length: > 0 } transitionMsg)
            {
                if (!endStraight)
                    return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock,
                        transitionMsg + " A straight approach is required for a reducer/transition at an open end.", ExpandSpan(spans[segCount - 1]));
                // Straight + transition: allowed as a reducer/transition (soft warning emitted below).
            }
            else
            {
                if (endStraight && !ctx.EndHasUnionRule)
                {
                    var msg = ctx.IsConduit
                        ? "The destination conduit has no Union/Coupling — approach at 90°/45° for a sweep bend instead."
                        : $"The destination {ctx.CategoryName} type has no union rule — approach with a turn so an elbow is used.";
                    return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock, msg, ExpandSpan(spans[segCount - 1]));
                }
                if (!endStraight)
                {
                    if (endBendDeg > MaxStandardBendDegrees)
                    {
                        return new RouteFeasibilityResult(
                            RoutePreviewSeverity.HardBlock,
                            $"Revit cannot turn {endBendDeg:0}° backward into the destination open end (max elbow turn is 90°).",
                            ExpandSpan(spans[segCount - 1]));
                    }
                    if (!ctx.EndHasElbowRule)
                    {
                        var msg = ctx.IsConduit
                            ? "The destination conduit type has no Bend (elbow) family assigned."
                            : $"The destination {ctx.CategoryName} type has no elbow rule in Routing Preferences.";
                        return new RouteFeasibilityResult(RoutePreviewSeverity.HardBlock, msg, ExpandSpan(spans[segCount - 1]));
                    }
                }
            }
        }

        // 6. Soft-Red Warnings (clickable! Warns when legs are too tight for standard fittings or off-angle)
        var warningSegments = new SortedSet<int>();
        string? primaryWarning = null;

        // Track rectangular duct orientation as before.
        var ductWidths = TrackDuctWidths(ctx, dirs);

        // Build a context for each normalized segment.
        // A normalized span retains the size of its first original segment.
        var segmentContexts = new RouteFeasibilityContext[segCount];

        for (var i = 0; i < segCount; i++)
        {
            if (sizes is null)
            {
                segmentContexts[i] = ctx;
                continue;
            }

            var size = sizes[spans[i].First];

            segmentContexts[i] = ctx with
            {
                DiameterMm = size.IsRound ? size.DiameterMm : 0,
                WidthMm = size.IsRound ? 0 : size.WidthMm,
                HeightMm = size.IsRound ? 0 : size.HeightMm
            };
        }

        for (var i = 0; i < segCount; i++)
        {
            var segmentCtx = segmentContexts[i];

            var startNeed = 0.0;
            var fittingsOnSeg = 0;

            if (i == 0)
            {
                if (ctx.StartKind == RouteStartKind.BranchTeeOrTap)
                {
                    startNeed = JunctionAllowanceMm(segmentCtx);
                    fittingsOnSeg++;
                }
                else if (ctx.StartKind == RouteStartKind.ExtendableOpenEnd && !extendSource)
                {
                    if (startStraight)
                    {
                        startNeed = UnionAllowanceMm(segmentCtx);
                        fittingsOnSeg++;
                    }
                    else if (ctx.StartOutward is { } sOutVec)
                    {
                        var inPlane = InPlaneSizeMm(
                            segmentCtx,
                            ViewportGeometry.Unit(sOutVec),
                            dirs[0],
                            ductWidths?[0]);

                        startNeed = ElbowAllowanceMm(segmentCtx, startBendDeg, inPlane);
                        fittingsOnSeg++;
                    }
                }
            }
            else if (interiorBends[i - 1] > StraightAngleDegrees)
            {
                var inPlane = InPlaneSizeMm(
                    segmentCtx,
                    dirs[i - 1],
                    dirs[i],
                    ductWidths?[i]);

                startNeed = ElbowAllowanceMm(
                    segmentCtx,
                    interiorBends[i - 1],
                    inPlane);

                fittingsOnSeg++;
            }

            var endNeed = 0.0;

            if (i < segCount - 1)
            {
                if (interiorBends[i] > StraightAngleDegrees)
                {
                    var inPlane = InPlaneSizeMm(
                        segmentCtx,
                        dirs[i],
                        dirs[i + 1],
                        ductWidths?[i]);

                    endNeed = ElbowAllowanceMm(
                        segmentCtx,
                        interiorBends[i],
                        inPlane);

                    fittingsOnSeg++;
                }
            }
            else if (ctx.EndKind == RouteEndKind.BranchTeeOrTap)
            {
                endNeed = JunctionAllowanceMm(segmentCtx);
                fittingsOnSeg++;
            }
            else if (ctx.EndKind == RouteEndKind.OpenEnd && ctx.EndOutward is { } eOutVec)
            {
                if (endStraight)
                {
                    endNeed = UnionAllowanceMm(segmentCtx);
                    fittingsOnSeg++;
                }
                else
                {
                    var inward = ViewportGeometry.Scale(
                        ViewportGeometry.Unit(eOutVec), -1);

                    var inPlane = InPlaneSizeMm(
                        segmentCtx,
                        dirs[i],
                        inward,
                        ductWidths?[i]);

                    endNeed = ElbowAllowanceMm(
                        segmentCtx,
                        endBendDeg,
                        inPlane);

                    fittingsOnSeg++;
                }
            }

            var needed = startNeed + endNeed;

            if (needed > 0 && lengths[i] + 1e-6 < needed)
            {
                foreach (var raw in ExpandSpan(spans[i]))
                    warningSegments.Add(raw);

                primaryWarning ??= fittingsOnSeg >= 2
                    ? $"Tight leg ({lengths[i]:0} mm < ~{Math.Ceiling(needed / 5.0) * 5:0} mm for two fittings) — Revit may fail to seat both fittings at Create unless compact families are loaded."
                    : $"Tight leg ({lengths[i]:0} mm < ~{Math.Ceiling(needed / 5.0) * 5:0} mm for fitting) — Revit may fail at Create unless compact families are loaded.";
            }
        }
        // Check non-standard bend angles (when Ortho is off)
        if (ctx.StartKind == RouteStartKind.ExtendableOpenEnd && !startStraight && startBendDeg > StraightAngleDegrees &&
            !IsStandardBendAngle(startBendDeg, ctx.IsConduit))
        {
            foreach (var raw in ExpandSpan(spans[0])) warningSegments.Add(raw);
            primaryWarning ??= $"Non-standard {startBendDeg:0.#}° turn at start — lookup-table elbows usually require 45° or 90° unless your fitting family is parametric.";
        }
        for (var i = 0; i < interiorBends.Length; i++)
        {
            if (interiorBends[i] > StraightAngleDegrees &&
    !IsStandardBendAngle(interiorBends[i], ctx.IsConduit))
            {
                foreach (var raw in ExpandSpans(spans[i], spans[i + 1])) warningSegments.Add(raw);
                primaryWarning ??= $"Non-standard {interiorBends[i]:0.#}° bend — lookup-table elbows usually require 45° or 90° unless your fitting family is parametric.";
            }
        }
        if (ctx.EndKind == RouteEndKind.OpenEnd && !endStraight && endBendDeg > StraightAngleDegrees &&
            !IsStandardBendAngle(endBendDeg, ctx.IsConduit))
        {
            foreach (var raw in ExpandSpan(spans[segCount - 1])) warningSegments.Add(raw);
            primaryWarning ??= $"Non-standard {endBendDeg:0.#}° turn at destination — lookup-table elbows usually require 45° or 90° unless your fitting family is parametric.";
        }

        if (ctx.StartNeedsTransition && (startStraight || ctx.StartReducerLegMm > 0))
        {
            foreach (var raw in ExpandSpan(spans[0])) warningSegments.Add(raw);
            primaryWarning ??= !ctx.IsPipe ? "A duct transition is required at the start."
                : startStraight || lengths[0] >= ctx.StartReducerLegMm ? "A pipe reducer is required at the start."
                : $"A pipe reducer is required at the start and this first leg is short ({lengths[0]:0} mm). If Create fails, make it at least {ctx.StartReducerLegMm:0} mm.";
        }

        if (ctx.EndSizeTransitionMessage is { Length: > 0 } tMsg && ctx.EndKind == RouteEndKind.OpenEnd && endStraight)
        {
            foreach (var raw in ExpandSpan(spans[segCount - 1])) warningSegments.Add(raw);
            primaryWarning ??= tMsg;
        }

        if (warningSegments.Count > 0 && primaryWarning is not null)
            return new RouteFeasibilityResult(RoutePreviewSeverity.SoftWarning, primaryWarning, warningSegments.ToArray());

        return RouteFeasibilityResult.Ok;
    }

    public static IReadOnlySet<int> FindSegmentsTouchingPoint(IReadOnlyList<RoutePoint> points, RoutePoint targetMm, double toleranceMm = 2.0)
    {
        var result = new HashSet<int>();
        if (points is null || points.Count < 2) return result;
        for (var i = 0; i < points.Count - 1; i++)
        {
            if (PointToSegmentDistance(targetMm, points[i], points[i + 1]) <= toleranceMm)
                result.Add(i);
        }
        return result;
    }

    private static double PointToSegmentDistance(RoutePoint p, RoutePoint a, RoutePoint b)
    {
        var ab = ViewportGeometry.Subtract(b, a);
        var lenSq = ViewportGeometry.Dot(ab, ab);
        if (lenSq <= 1e-12) return RouteGeometry.Distance(p, a);
        var t = Math.Clamp(ViewportGeometry.Dot(ViewportGeometry.Subtract(p, a), ab) / lenSq, 0.0, 1.0);
        var proj = ViewportGeometry.Add(a, ViewportGeometry.Scale(ab, t));
        return RouteGeometry.Distance(p, proj);
    }

    private static double OuterSizeMm(RouteFeasibilityContext ctx)
    {
        var raw = ctx.IsRectangularDuct ? Math.Max(ctx.WidthMm, ctx.HeightMm) : ctx.DiameterMm;
        return double.IsFinite(raw) && raw > 0 ? raw : 50.0;
    }

    private static RoutePoint[]? TrackDuctWidths(RouteFeasibilityContext ctx, RoutePoint[] dirs)
    {
        if (!ctx.IsRectangularDuct || dirs.Length == 0) return null;
        var widths = new RoutePoint[dirs.Length];
        if (ctx.StartDuctFrame is { IsRectangular: true } sf)
        {
            var sTan = ViewportGeometry.Unit(sf.TangentOrAxis);
            var sW = ViewportGeometry.Unit(sf.WidthAxis);
            widths[0] = DuctGeometry.TransportWidth(sW, sTan, dirs[0]);
        }
        else
        {
            // Standalone rectangular duct: horizontal runs default width to horizontal XY.
            var refUp = Math.Abs(dirs[0].Z) < 0.95 ? new RoutePoint(0, 0, 1) : new RoutePoint(0, 1, 0);
            widths[0] = ViewportGeometry.Unit(Cross(refUp, dirs[0]));
        }
        for (var i = 1; i < dirs.Length; i++)
            widths[i] = DuctGeometry.TransportWidth(widths[i - 1], dirs[i - 1], dirs[i]);
        return widths;
    }

    private static double InPlaneSizeMm(RouteFeasibilityContext ctx, RoutePoint dirA, RoutePoint dirB, RoutePoint? widthAxis)
    {
        if (!ctx.IsRectangularDuct || ctx.WidthMm <= 0 || ctx.HeightMm <= 0)
            return OuterSizeMm(ctx);
        var cross = Cross(dirA, dirB);
        var norm = Math.Sqrt(ViewportGeometry.Dot(cross, cross));
        if (norm <= 1e-6 || widthAxis is not { } w)
            return Math.Min(ctx.WidthMm, ctx.HeightMm);
        var bendAxis = ViewportGeometry.Scale(cross, 1.0 / norm);
        // Bending around the width axis sweeps the height dimension in-plane (easy way), and vice versa.
        return Math.Abs(ViewportGeometry.Dot(bendAxis, ViewportGeometry.Unit(w))) >= 0.707
            ? ctx.HeightMm
            : ctx.WidthMm;
    }

    private static double ElbowAllowanceMm(RouteFeasibilityContext ctx, double bendDegrees, double inPlaneSizeMm)
    {
        var halfRad = Math.Clamp(bendDegrees, 5.0, 95.0) * Math.PI / 360.0;
        var tanHalf = Math.Tan(halfRad);
        if (ctx.IsConduit)
        {
            var radius = SuggestionFitRoom.ConduitBendRadiusMm(OuterSizeMm(ctx));
            return radius * tanHalf + 5.0;
        }
        return Math.Max(40.0, inPlaneSizeMm * (0.25 + 0.60 * tanHalf));
    }

    private static double JunctionAllowanceMm(RouteFeasibilityContext ctx) =>
        ctx.IsConduit ? Math.Max(60.0, 1.2 * OuterSizeMm(ctx)) : Math.Max(45.0, 0.85 * OuterSizeMm(ctx));

    private static double UnionAllowanceMm(RouteFeasibilityContext ctx) =>
        ctx.IsConduit ? Math.Max(25.0, 0.5 * OuterSizeMm(ctx)) : Math.Max(20.0, 0.30 * OuterSizeMm(ctx));

    private static bool IsStandardBendAngle(double bendDegrees, bool isConduit)
    {
        var table = isConduit ? ConduitAngles : PipeDuctAngles;
        foreach (var target in table)
            if (Math.Abs(bendDegrees - target) <= StandardAngleToleranceDegrees)
                return true;
        return false;
    }

    private static double AngleDegrees(RoutePoint unitA, RoutePoint unitB) =>
        Math.Acos(Math.Clamp(ViewportGeometry.Dot(unitA, unitB), -1.0, 1.0)) * 180.0 / Math.PI;

    public static string FormatBendAngle(double degrees)
    {
        if (!double.IsFinite(degrees) || degrees < 0 || degrees > 180)
            throw new ArgumentException(
                "Bend angle must be finite and between 0 and 180 degrees.");

        return FormattableString.Invariant($"{degrees:0.#}°");
    }

    private static RoutePoint Cross(RoutePoint a, RoutePoint b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static int[] ExpandSpan((int First, int Last) span) =>
        Enumerable.Range(span.First, span.Last - span.First + 1).ToArray();

    private static int[] ExpandSpans((int First, int Last) a, (int First, int Last) b) =>
        ExpandSpan(a).Concat(ExpandSpan(b)).Distinct().OrderBy(x => x).ToArray();

    private static bool TryNormalizeWithSpans(
    IReadOnlyList<RoutePoint> points,
    double minimumLength,
    IReadOnlyList<RouteSizeSpec>? sizes,
    out List<RoutePoint> normPoints,
    out List<(int First, int Last)> spans,
    out string error)
    {
        normPoints = new List<RoutePoint>();
        spans = new List<(int First, int Last)>();
        error = string.Empty;
        if (points.Count < 2 || points.Count > RouteGeometry.MaxPoints)
        {
            error = $"A route needs 2 to {RouteGeometry.MaxPoints} points.";
            return false;
        }
        if (!double.IsFinite(minimumLength) || minimumLength <= 0)
        {
            error = "Minimum segment length must be positive.";
            return false;
        }

        for (var rawIdx = 0; rawIdx < points.Count; rawIdx++)
        {
            var point = points[rawIdx];
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z))
            {
                error = "Route coordinates must be finite.";
                return false;
            }
            if (normPoints.Count > 0 && RouteGeometry.Distance(normPoints[^1], point) < minimumLength)
            {
                error = $"A route segment is shorter than {minimumLength:0.##} mm. Remove duplicate or nearby points.";
                return false;
            }
            var firstSeg = rawIdx - 1;
            while (normPoints.Count >= 2)
            {
                var a = normPoints[^2];
                var b = normPoints[^1];
                var ab = RouteGeometry.Distance(a, b);
                var bc = RouteGeometry.Distance(b, point);
                var dot = ((b.X - a.X) / ab) * ((point.X - b.X) / bc) +
                          ((b.Y - a.Y) / ab) * ((point.Y - b.Y) / bc) +
                          ((b.Z - a.Z) / ab) * ((point.Z - b.Z) / bc);
                if (dot < -1 + 1e-10)
                {
                    error = "A route doubles back on itself. Remove the reversing point.";
                    return false;
                }
                if (dot < 1 - 1e-10) break;

                // Keep a straight boundary when the adjacent segment sizes differ.
                // This allows fitting allowances to use the correct segment dimensions.
                if (sizes is not null &&
                    !SizeTransition.Same(sizes[firstSeg - 1], sizes[firstSeg]))
                {
                    break;
                }
                normPoints.RemoveAt(normPoints.Count - 1);
                firstSeg = spans[^1].First;
                spans.RemoveAt(spans.Count - 1);
            }
            normPoints.Add(point);
            if (rawIdx > 0) spans.Add((firstSeg, rawIdx - 1));
        }
        return true;
    }
}
