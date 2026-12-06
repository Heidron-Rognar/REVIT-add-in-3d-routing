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
    // All lengths/coordinates use the same units. Gap is along the centerline,
    // NOT the vertical separation for a sloped run. Both outer pieces are kept.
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
        if (center < 0 || center > 1) return new(BomGapDecision.Unchanged, 0, 0, "Run is wholly on one side of the plane.");
        var half = cut.GapLength / length / 2;
        var first = center - half; var second = center + half;
        if (half <= 0 || first >= second) return new(BomGapDecision.Review, first, second, "The requested gap is not numerically representable on this run.");
        if (first <= 0 || second >= 1 || length * first < minimumSegment || length * (1 - second) < minimumSegment)
            return new(BomGapDecision.Review, first, second, "A centered gap would consume an endpoint or leave a too-short retained piece.");
        return new(BomGapDecision.Split, first, second, "Keep BOTH outer pieces; remove only the centered gap length.");
    }
}

public enum BomTrimAction { SplitWithGap, Review }
public sealed record BomTrimItem(long Id, string Category, string Name, BomTrimAction Action, string Reason, double MinZ, double MaxZ)
{
    public string Proposed => Action == BomTrimAction.SplitWithGap ? "Split with 1 mm gap · keep both" : "Skip — leave unchanged";
}
public sealed record BomTrimSnapshot(IReadOnlyList<BomTrimItem> Items, int Kept, int Protected);
