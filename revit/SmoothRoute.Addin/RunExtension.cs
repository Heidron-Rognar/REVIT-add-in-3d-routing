namespace SmoothRoute;

// A straight route out of an open run end is not a connection: the pipe, duct or conduit itself
// gets longer and the route continues from its new end, so no union, coupling or elbow is
// inserted and the opposite end stays exactly where it is. This file is the arithmetic and the
// rules only; the source classes read the model and write one LocationCurve.
public readonly record struct RunExtensionCheck(double OldLengthMm, double NewLengthMm);

public static class RunExtension
{
    // `staysPut` is the end that must not move, `moves` is the picked open end, and `target` is
    // the route's own first point — used as-is, never recomputed, so a fitting placed there meets
    // the extended end exactly. Only the distance along the same axis may change: a target that
    // would rotate or shift the run is refused, because then it is not the same run any more.
    public static RunExtensionCheck Validate(RoutePoint staysPut, RoutePoint moves, RoutePoint target,
        double minimumLengthMm = 100)
    {
        foreach (var point in new[] { staysPut, moves, target })
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z))
                throw new ArgumentException("The run endpoints must be finite coordinates.");
        if (!double.IsFinite(minimumLengthMm) || minimumLengthMm <= 0)
            throw new ArgumentException("The minimum run length must be positive.");
        var oldLength = RouteGeometry.Distance(staysPut, moves);
        if (oldLength <= 1e-9)
            throw new ArgumentException("This run has no measurable length, so it cannot be lengthened along its axis.");
        var newLength = RouteGeometry.Distance(staysPut, target);
        if (Math.Abs(newLength - oldLength) <= 1e-9)
            throw new ArgumentException("The first route segment has no length, so there is nothing to lengthen.");
        if (newLength < minimumLengthMm)
            throw new ArgumentException($"That would leave the run {newLength:0.#} mm long. Revit needs at least " +
                $"{minimumLengthMm:0.#} mm of straight run, so keep the first segment longer.");
        // A route leaves the open end outward, so the only lengthening it can express is a longer
        // run. A target inside the pipe belongs to a reversal, which is rejected before this point.
        if (newLength < oldLength - 1e-9)
            throw new ArgumentException("The first route segment would end inside the run instead of beyond its " +
                "open end. Draw outward from the end to lengthen it.");
        if (!SameAxis(staysPut, moves, staysPut, target))
            throw new ArgumentException("The first route segment does not continue along this run, so it is a turn " +
                "(elbow) and not a lengthening.");
        return new RunExtensionCheck(oldLength, newLength);
    }

    // Same axis test the rest of the add-in uses: the lengthened run must still point exactly the
    // way it did, or the entity that was changed is not the entity that was picked.
    public static bool SameAxis(RoutePoint beforeStaysPut, RoutePoint beforeMoves,
        RoutePoint afterStaysPut, RoutePoint afterMoves, double tolerance = 1e-6)
    {
        var before = RouteGeometry.Distance(beforeStaysPut, beforeMoves);
        var after = RouteGeometry.Distance(afterStaysPut, afterMoves);
        if (before <= tolerance || after <= tolerance) return false;
        var ax = (beforeMoves.X - beforeStaysPut.X) / before;
        var ay = (beforeMoves.Y - beforeStaysPut.Y) / before;
        var az = (beforeMoves.Z - beforeStaysPut.Z) / before;
        var bx = (afterMoves.X - afterStaysPut.X) / after;
        var by = (afterMoves.Y - afterStaysPut.Y) / after;
        var bz = (afterMoves.Z - afterStaysPut.Z) / after;
        return Math.Abs(ax * bx + ay * by + az * bz - 1) <= tolerance;
    }
}
