namespace SmoothRoute;

public enum BomGapDecision { Unchanged, Split, Review }
public readonly record struct BomGapCut(double Elevation, double GapLength)
{
    public const double GapMillimeters = 1;
    public const double GapFeet = GapMillimeters / 304.8;
    public void Validate()
    {
        if (!double.IsFinite(Elevation) || !double.IsFinite(GapLength) || GapLength <= 0)
            throw new ArgumentException("Invalid gap plane or width.");
    }
}
public readonly record struct BomGapPlan(BomGapDecision Decision, double FirstFraction, double SecondFraction, string Reason);

public static class BomGapGeometry
{
    // Legacy plane-based planner remains available for geometry checks. The live
    // cutter uses projected stroke intersections and PlanAtFraction below.
    public static BomGapPlan Plan(BomGapCut cut, double startZ, double endZ, double length, double minimumSegment)
    {
        cut.Validate();
        if (!double.IsFinite(startZ) || !double.IsFinite(endZ) || !double.IsFinite(length) || length <= 0 ||
            !double.IsFinite(minimumSegment) || minimumSegment <= 0)
            throw new ArgumentException("Invalid straight-run geometry or minimum length.");
        if (startZ == endZ)
            return startZ == cut.Elevation
                ? new(BomGapDecision.Review, 0, 0, "Run lies in the plane; there is no unique centerline crossing.")
                : new(BomGapDecision.Unchanged, 0, 0, "Run does not cross the plane.");
        var center = (cut.Elevation - startZ) / (endZ - startZ);
        if (!double.IsFinite(center)) throw new ArgumentException("Invalid plane intersection.");
        return center < 0 || center > 1
            ? new(BomGapDecision.Unchanged, 0, 0, "Run is wholly on one side of the plane.")
            : PlanAtFraction(center, cut.GapLength, length, minimumSegment);
    }

    // Center a gap of the requested length at a 0..1 position along the actual
    // straight. The position comes from the finite 2D stroke/run intersection.
    public static BomGapPlan PlanAtFraction(double center, double gapLength, double length, double minimumSegment)
    {
        if (!double.IsFinite(center) || center < 0 || center > 1 || !double.IsFinite(gapLength) || gapLength <= 0 ||
            !double.IsFinite(length) || length <= 0 || !double.IsFinite(minimumSegment) || minimumSegment <= 0)
            throw new ArgumentException("Invalid straight-run intersection or minimum length.");
        var half = gapLength / length / 2;
        var first = center - half; var second = center + half;
        if (half <= 0 || first >= second) return new(BomGapDecision.Review, first, second, "The requested gap is not numerically representable on this run.");
        if (first <= 0 || second >= 1 || length * first < minimumSegment || length * (1 - second) < minimumSegment)
            return new(BomGapDecision.Review, first, second, "A centered gap would consume an endpoint or leave a too-short retained piece.");
        return new(BomGapDecision.Split, first, second, "Keep BOTH outer pieces; remove only the centered gap length.");
    }
}

public enum BomTrimAction { SplitWithGap, Skip }
public sealed record BomTrimItem(long Id, string Category, string Name, BomTrimAction Action, string Reason);
public sealed record BomTrimSnapshot(IReadOnlyList<BomTrimItem> Items);
