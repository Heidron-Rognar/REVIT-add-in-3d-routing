namespace SmoothRoute;

public sealed record BomTrimLink(long OwnerId, string Ports);
public sealed record BomTrimState(string RuntimeType, long TypeId, string Geometry, string Parameters, IReadOnlyList<BomTrimLink> Connections);

// A DocumentChanged notification alone does not prove a retained fitting moved.
// Permit only an explicitly captured, unchanged state; never category-wide immunity.
public static class BomTrimStateCheck
{
    public static bool Unchanged(BomTrimState? before, BomTrimState? after, IReadOnlyDictionary<long, long> retainedRunIds, out string reason, IReadOnlySet<BomTrimLink>? expectedReleased = null)
    {
        reason = "No complete before/after state was available.";
        if (before is null || after is null) return false;
        if (before.RuntimeType != after.RuntimeType || before.TypeId != after.TypeId) { reason = "Native class/type changed."; return false; }
        if (before.Geometry != after.Geometry) { reason = "Geometry, placement or connector profile changed."; return false; }
        if (before.Parameters != after.Parameters) { reason = "Parameter/schedule data changed."; return false; }
        long Resolve(long id) => retainedRunIds.TryGetValue(id, out var replacement) ? replacement : id;
        var expected = before.Connections.Where(c => expectedReleased?.Contains(c) != true).Select(c => new BomTrimLink(Resolve(c.OwnerId), c.Ports)).OrderBy(c => c.OwnerId).ThenBy(c => c.Ports, StringComparer.Ordinal).ToArray();
        var actual = after.Connections.OrderBy(c => c.OwnerId).ThenBy(c => c.Ports, StringComparer.Ordinal).ToArray();
        if (!expected.SequenceEqual(actual)) { reason = "Physical connectivity changed beyond explicitly released ports or the verified retained-run ID replacement."; return false; }
        reason = "Verified unchanged geometry, native type, parameters and physical connectivity."; return true;
    }
}
