namespace SmoothRoute;

// Lengthening an existing run is not a connection: the same pipe element gets a longer
// centreline, so no union, elbow, coupling or new segment is introduced and the opposite end
// stays exactly where it is (including anything connected to it). This file is the arithmetic
// and the rules only; the command reads the model and writes one LocationCurve.
public readonly record struct PipeExtensionPlan(RoutePoint FixedEnd, RoutePoint NewEnd,
    double OldLengthMm, double NewLengthMm, double DeltaMm);

public static class PipeExtension
{
    // `staysPut` is the end that must not move; `moves` is the picked, open end. A positive
    // delta lengthens, a negative one shortens. Only the distance along the same axis changes,
    // so the run cannot rotate, shift sideways or change its slope.
    public static PipeExtensionPlan Plan(RoutePoint staysPut, RoutePoint moves, double deltaMm,
        double minimumLengthMm = 100)
    {
        foreach (var point in new[] { staysPut, moves })
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z))
                throw new ArgumentException("The pipe endpoints must be finite coordinates.");
        if (!double.IsFinite(minimumLengthMm) || minimumLengthMm <= 0)
            throw new ArgumentException("The minimum pipe length must be positive.");
        var length = RouteGeometry.Distance(staysPut, moves);
        if (length <= 1e-9)
            throw new ArgumentException("This pipe has no measurable length, so it cannot be extended along its axis.");
        if (!double.IsFinite(deltaMm))
            throw new ArgumentException("Enter the length to add in mm.");
        if (Math.Abs(deltaMm) < 1e-9)
            throw new ArgumentException("Enter how much longer the pipe should be (use a negative value to shorten it).");
        var newLength = length + deltaMm;
        if (newLength < minimumLengthMm)
            throw new ArgumentException($"That would leave the pipe {newLength:0.#} mm long. Revit needs at least " +
                $"{minimumLengthMm:0.#} mm of straight pipe, so shorten it by less than {length - minimumLengthMm:0.#} mm.");
        var axis = new RoutePoint((moves.X - staysPut.X) / length, (moves.Y - staysPut.Y) / length,
            (moves.Z - staysPut.Z) / length);
        var newEnd = new RoutePoint(moves.X + axis.X * deltaMm, moves.Y + axis.Y * deltaMm, moves.Z + axis.Z * deltaMm);
        return new PipeExtensionPlan(staysPut, newEnd, length, newLength, deltaMm);
    }

    // Same axis test the rest of the add-in uses: the extended run must still point exactly the
    // way it did, or the entity that was lengthened is not the entity that was picked.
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
