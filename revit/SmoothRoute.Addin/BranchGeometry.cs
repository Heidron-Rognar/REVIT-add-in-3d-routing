namespace SmoothRoute;

// Revit-independent mm geometry for an interior tee anchor. Click projection is in the view
// plane: GlobalPoint.Z on a pipe's surface/plan view is not a reliable centreline elevation.
public static class BranchGeometry
{
    public static RoutePoint ProjectPick(RoutePoint start, RoutePoint end, RoutePoint click,
        RoutePoint viewRight, RoutePoint viewUp, double clearanceMm)
    {
        static bool Finite(RoutePoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
        if (!Finite(start) || !Finite(end) || !Finite(click) || !Finite(viewRight) || !Finite(viewUp) ||
            !double.IsFinite(clearanceMm) || clearanceMm <= 0)
            throw new ArgumentException("Tee picking requires finite points and positive end clearance.");
        var axis = ViewportGeometry.Subtract(end, start);
        var length = RouteGeometry.Distance(start, end);
        if (length <= 2 * clearanceMm) throw new ArgumentException("This run is too short for an interior branch. Choose a longer run or use an open-end extension.");
        var x = ViewportGeometry.Dot(axis, viewRight); var y = ViewportGeometry.Dot(axis, viewUp);
        var denominator = x * x + y * y;
        if (denominator < 1 || Math.Sqrt(denominator) / length < 0.05)
            throw new ArgumentException("The run is nearly end-on in this view. Orbit to see its length before picking a tee position.");
        var delta = ViewportGeometry.Subtract(click, start);
        var t = (ViewportGeometry.Dot(delta, viewRight) * x + ViewportGeometry.Dot(delta, viewUp) * y) / denominator;
        if (t <= 0 || t >= 1 || t * length < clearanceMm || (1 - t) * length < clearanceMm)
            throw new ArgumentException($"Pick an interior point at least {clearanceMm:0.##} mm from either end. This guard is not a fitting-clearance guarantee.");
        return ViewportGeometry.Add(start, ViewportGeometry.Scale(axis, t));
    }

    // Smart-start classification: one pick on a straight run is an interior
    // branch only when it is at least the same clearance away from both ends.
    // Anything nearer an end (or off the projected segment) is an open-end pick,
    // which keeps the "click the end to extend, click the middle to branch" rule.
    public static bool IsInteriorPick(RoutePoint start, RoutePoint end, RoutePoint click,
        RoutePoint viewRight, RoutePoint viewUp, double clearanceMm)
    {
        static bool Finite(RoutePoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
        if (!Finite(start) || !Finite(end) || !Finite(click) || !Finite(viewRight) || !Finite(viewUp) ||
            !double.IsFinite(clearanceMm) || clearanceMm <= 0)
            throw new ArgumentException("Source picking requires finite points and positive end clearance.");
        var length = RouteGeometry.Distance(start, end);
        if (length <= 2 * clearanceMm) return false; // No room for an interior split; treat as an end.
        var axis = ViewportGeometry.Subtract(end, start);
        var x = ViewportGeometry.Dot(axis, viewRight); var y = ViewportGeometry.Dot(axis, viewUp);
        var denominator = x * x + y * y;
        if (denominator < 1 || Math.Sqrt(denominator) / length < 0.05)
            throw new ArgumentException("The run is nearly end-on in this view. Orbit so its length is visible before picking, or use the explicit Start options.");
        var delta = ViewportGeometry.Subtract(click, start);
        var t = (ViewportGeometry.Dot(delta, viewRight) * x + ViewportGeometry.Dot(delta, viewUp) * y) / denominator;
        return double.IsFinite(t) && t > 0 && t < 1 && t * length > clearanceMm && (1 - t) * length > clearanceMm;
    }

    public static void ValidatePerpendicular(RoutePoint runAxis, RoutePoint branchDirection) =>
        ValidateBranchAngle(runAxis, branchDirection, allow45: false);

    // Pipe mains may take a 45° wye/lateral as well as a 90° tee. The angle is
    // decided by the drawn first segment; Revit still has to supply a matching
    // junction fitting, which is verified after the split.
    public static void ValidateBranchAngle(RoutePoint runAxis, RoutePoint branchDirection, bool allow45) =>
        _ = RequestedBranchAngle(runAxis, branchDirection, allow45);

    // Returns 45 or 90 (the angle between the run axis and the branch), tolerating
    // the small floating-point error left after snapping. A 135° direction is the
    // same 45° wye mirrored along the main.
    public static int RequestedBranchAngle(RoutePoint runAxis, RoutePoint branchDirection, bool allow45)
    {
        var a = RouteGeometry.Distance(new RoutePoint(0, 0, 0), runAxis);
        var b = RouteGeometry.Distance(new RoutePoint(0, 0, 0), branchDirection);
        if (!double.IsFinite(a) || !double.IsFinite(b) || a <= 1e-12 || b <= 1e-12)
            throw new ArgumentException("Tee directions must be finite and nonzero.");
        var cosine = Math.Clamp(ViewportGeometry.Dot(ViewportGeometry.Scale(runAxis, 1 / a), ViewportGeometry.Scale(branchDirection, 1 / b)), -1, 1);
        var degrees = Math.Acos(cosine) * 180 / Math.PI;
        if (allow45 && (Math.Abs(degrees - 45) <= 0.5 || Math.Abs(degrees - 135) <= 0.5)) return 45;
        if (Math.Abs(degrees - 90) <= 0.5) return 90;
        throw new ArgumentException(allow45
            ? "A pipe branch must leave the main at exactly 45° (wye/lateral) or 90° (tee). Use Tab → Q for the in-plane 45° lock, or route a 90° tee."
            : "Interior branches require a 90° branch segment, perpendicular to the selected run. Change the plane/direction; no inline or angled wye branch is supported in this mode.");
    }

    // A tee, wye or elbow trims the new leg back to its own outlet, so the finished leg no longer STARTS at
    // the joint; its centreline must still run through it. 1 mm sideways covers a drawn angle slightly off
    // the fitting's own (0.5° is allowed above) and still catches an eccentric reducer moving the leg.
    public static bool RunsThrough(RoutePoint joint, RoutePoint legPoint, RoutePoint legDirection, double toleranceMm = 1)
    {
        var length = RouteGeometry.Distance(new RoutePoint(0, 0, 0), legDirection);
        if (!double.IsFinite(length) || length <= 1e-12) return false;
        var axis = ViewportGeometry.Scale(legDirection, 1 / length);
        var offset = ViewportGeometry.Subtract(legPoint, joint);
        var along = ViewportGeometry.Scale(axis, ViewportGeometry.Dot(offset, axis));
        return RouteGeometry.Distance(offset, along) <= toleranceMm;
    }

    // Snap the first branch point onto the nearest allowed ray so hand-drawn picks
    // still produce an exact 45°/90° junction. Preview uses the same snap, so the
    // accepted point is what the user already saw.
    public static RoutePoint SnapBranchPoint(RoutePoint runAxis, RoutePoint anchor, RoutePoint candidate, bool allow45)
    {
        static bool Finite(RoutePoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
        if (!Finite(runAxis) || !Finite(anchor) || !Finite(candidate))
            throw new ArgumentException("Branch picking requires finite points.");
        var length = RouteGeometry.Distance(new RoutePoint(0, 0, 0), runAxis);
        if (!double.IsFinite(length) || length <= 1e-12) throw new ArgumentException("The main run direction is invalid.");
        var axis = ViewportGeometry.Scale(runAxis, 1 / length);
        var delta = ViewportGeometry.Subtract(candidate, anchor);
        var axial = ViewportGeometry.Dot(delta, axis);
        var perpendicular = ViewportGeometry.Subtract(delta, ViewportGeometry.Scale(axis, axial));
        var perpendicularLength = RouteGeometry.Distance(new RoutePoint(0, 0, 0), perpendicular);
        if (!double.IsFinite(perpendicularLength) || perpendicularLength <= 1e-9)
            return candidate; // Clicked along the main axis: leave it, validation explains what is missing.
        var degrees = Math.Atan2(perpendicularLength, Math.Abs(axial)) * 180 / Math.PI;
        if (!allow45 || Math.Abs(degrees - 45) >= 22.5) return ViewportGeometry.Add(anchor, perpendicular);
        var scale = Math.Abs(axial) / perpendicularLength;
        return ViewportGeometry.Add(ViewportGeometry.Add(anchor, ViewportGeometry.Scale(axis, axial)), ViewportGeometry.Scale(perpendicular, scale));
    }

    // All four perpendicular unit directions around `runAxis`, used by 90° tee/tap branches.
    public static IReadOnlyList<RoutePoint> PerpendicularDirections(RoutePoint runAxis)
    {
        var length = RouteGeometry.Distance(new RoutePoint(0, 0, 0), runAxis);
        if (!double.IsFinite(length) || length <= 1e-12)
            throw new ArgumentException("The main run direction must be finite and nonzero.");
        var axis = ViewportGeometry.Scale(runAxis, 1 / length);
        if (Math.Abs(axis.Z) > 0.99)
        {
            return new[]
            {
                new RoutePoint(1, 0, 0), new RoutePoint(-1, 0, 0),
                new RoutePoint(0, 1, 0), new RoutePoint(0, -1, 0)
            };
        }
        // axis × +Z gives a horizontal side vector; normalise it and pair with ±Z.
        var rawSide = new RoutePoint(axis.Y, -axis.X, 0);
        var sideLength = RouteGeometry.Distance(new RoutePoint(0, 0, 0), rawSide);
        var side = ViewportGeometry.Scale(rawSide, 1 / sideLength);
        var up = new RoutePoint(0, 0, 1);
        // Project `up` orthogonal to `axis` so sloped mains still get true 90° directions.
        var orthoUp = ViewportGeometry.Subtract(up, ViewportGeometry.Scale(axis, ViewportGeometry.Dot(up, axis)));
        var orthoUpLength = RouteGeometry.Distance(new RoutePoint(0, 0, 0), orthoUp);
        orthoUp = ViewportGeometry.Scale(orthoUp, 1 / orthoUpLength);
        return new[]
        {
            side, ViewportGeometry.Scale(side, -1),
            orthoUp, ViewportGeometry.Scale(orthoUp, -1)
        };
    }

    // Eight 45° wye/lateral unit directions around `runAxis`: forward and backward along the
    // main paired with each of the four perpendicular directions. Enables 1-elbow 45°-only
    // suggestions from a pipe interior branch.
    public static IReadOnlyList<RoutePoint> WyeDirections(RoutePoint runAxis)
    {
        var length = RouteGeometry.Distance(new RoutePoint(0, 0, 0), runAxis);
        if (!double.IsFinite(length) || length <= 1e-12)
            throw new ArgumentException("The main run direction must be finite and nonzero.");
        var axis = ViewportGeometry.Scale(runAxis, 1 / length);
        var perpendiculars = PerpendicularDirections(axis);
        var invSqrt2 = Math.Sqrt(0.5);
        var wyes = new List<RoutePoint>(perpendiculars.Count * 2);
        foreach (var sign in new[] { 1d, -1d })
            foreach (var perp in perpendiculars)
                wyes.Add(ViewportGeometry.Scale(
                    ViewportGeometry.Add(ViewportGeometry.Scale(axis, sign), perp), invSqrt2));
        return wyes;
    }
}
