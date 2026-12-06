namespace SmoothRoute;

public enum BomTrimSide { Above, Below }
public enum BomTrimRegion { Keep, Outside, Crossing }

// World/internal Z, not screen Y or project/shared elevation labels. No Revit API.
public readonly record struct BomTrimCut(double Elevation, BomTrimSide Side)
{
    public double SignedDistance(double z) => Side == BomTrimSide.Above ? z - Elevation : Elevation - z;
    public void Validate()
    {
        if (!double.IsFinite(Elevation) || !Enum.IsDefined(Side)) throw new ArgumentException("Invalid cut plane or keep side.");
    }
    public BomTrimRegion Classify(double minimumZ, double maximumZ, double tolerance)
    {
        Validate();
        if (!double.IsFinite(minimumZ) || !double.IsFinite(maximumZ) || minimumZ > maximumZ || !double.IsFinite(tolerance) || tolerance < 0)
            throw new ArgumentException("Invalid element bounds or cut tolerance.");
        var a = SignedDistance(minimumZ); var b = SignedDistance(maximumZ);
        if (Math.Min(a, b) >= -tolerance) return BomTrimRegion.Keep;
        if (Math.Max(a, b) < -tolerance) return BomTrimRegion.Outside;
        return BomTrimRegion.Crossing;
    }
    public bool TrySplit(double startZ, double endZ, double length, double minimumLength, out double fraction, out bool keepStart)
    {
        Validate(); fraction = 0; keepStart = false;
        if (!double.IsFinite(startZ) || !double.IsFinite(endZ) || !double.IsFinite(length) || !double.IsFinite(minimumLength) || minimumLength <= 0 || length <= 0) return false;
        var a = SignedDistance(startZ); var b = SignedDistance(endZ);
        if (a == 0 || b == 0 || Math.Sign(a) == Math.Sign(b)) return false;
        fraction = (Elevation - startZ) / (endZ - startZ); keepStart = a > 0;
        return double.IsFinite(fraction) && fraction > 0 && fraction < 1 &&
            length * fraction >= minimumLength && length * (1 - fraction) >= minimumLength;
    }
}

public enum BomTrimAction { DeleteOutside, TrimRun, Review }
public sealed record BomTrimItem(long Id, string Category, string Name, BomTrimAction Action, string Reason, double MinZ, double MaxZ)
{
    public string Proposed => Action switch
    {
        BomTrimAction.DeleteOutside => "Delete outside",
        BomTrimAction.TrimRun => "Split + discard outside",
        _ => "Leave + yellow / review"
    };
}
public sealed record BomTrimSnapshot(IReadOnlyList<BomTrimItem> Items, int Kept, int Protected);

public static class BomTrimSafety
{
    // A deletion may only consume independently approved outside elements. A split
    // may additionally delete its one discarded segment. Never allow a dependency
    // cascade into an annotation, datum, kept/crossing object or unknown new object.
    public static bool AllowsDeletion(IEnumerable<long> actual, IEnumerable<long> approvedOutside, long? discardedSegment = null)
    {
        var allowed = approvedOutside.ToHashSet();
        if (discardedSegment.HasValue) allowed.Add(discardedSegment.Value);
        var removed = actual.ToArray();
        return removed.Length > 0 && removed.All(allowed.Contains);
    }
}
