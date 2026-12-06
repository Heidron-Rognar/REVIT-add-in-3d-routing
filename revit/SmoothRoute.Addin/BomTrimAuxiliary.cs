namespace SmoothRoute;

// No permission follows from "uncategorized" or CLR=Element alone. Every fact
// below must be positively read from Revit; missing evidence fails closed.
public sealed record BomTrimAuxiliaryEvidence
{
    public bool AddedInThisTransaction { get; init; }
    public bool BareElement { get; init; }
    public bool EmptyIdentity { get; init; }
    public bool NoPresentation { get; init; }
    public bool NoPlacement { get; init; }
    public bool NoGeometryOrMaterials { get; init; }
    public bool NoOwnDependents { get; init; }
    public bool MatchesOriginalDependentSchema { get; init; }
    public bool DependentOfNewRun { get; init; }
    public bool DependentOfOtherRetainedRoot { get; init; } = true;
}

public static class BomTrimAuxiliaryCheck
{
    public static bool Allows(BomTrimAuxiliaryEvidence evidence, out string reason)
    {
        var failures = new List<string>();
        if (!evidence.AddedInThisTransaction) failures.Add("not newly added in this split");
        if (!evidence.BareElement) failures.Add("not the bare Revit Element class");
        if (!evidence.EmptyIdentity) failures.Add("has a category, name or native type");
        if (!evidence.NoPresentation) failures.Add("has a view owner or view-specific presentation");
        if (!evidence.NoPlacement) failures.Add("has placement, pin, group, assembly or design-option state");
        if (!evidence.NoGeometryOrMaterials) failures.Add("geometry, bounds or materials present/unreadable");
        if (!evidence.NoOwnDependents) failures.Add("has its own dependents or dependencies unreadable");
        if (!evidence.MatchesOriginalDependentSchema) failures.Add("no matching nonphysical dependent schema on the original run before splitting");
        if (!evidence.DependentOfNewRun) failures.Add("not a reported dependent of the new native run");
        if (evidence.DependentOfOtherRetainedRoot) failures.Add("also a dependent of another retained run/neighbor, or that check was incomplete");
        reason = failures.Count == 0
            ? "Verified new-run dependent matching an original nonphysical dependent schema; no geometry, materials, placement or view presentation."
            : string.Join("; ", failures);
        return failures.Count == 0;
    }
}
