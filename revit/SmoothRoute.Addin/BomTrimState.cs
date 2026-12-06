namespace SmoothRoute;

public sealed record BomTrimLink(long OwnerId, string Ports);
public sealed record BomTrimState(string RuntimeType, long TypeId, string Geometry, string Parameters, IReadOnlyList<BomTrimLink> Connections);

// Both outer connections survive a gap. Only a specific original port's run ID
// may be replaced by the new half's ID; never remap every link to an old run.
public static class BomTrimStateCheck
{
    public static bool Unchanged(BomTrimState? before, BomTrimState? after, IReadOnlyDictionary<BomTrimLink, BomTrimLink> replacements, out string reason)
    {
        reason = "No complete before/after state was available.";
        if (before is null || after is null) return false;
        if (before.RuntimeType != after.RuntimeType || before.TypeId != after.TypeId) { reason = "Native class/type changed."; return false; }
        if (before.Geometry != after.Geometry) { reason = "Geometry, placement or connector profile changed."; return false; }
        if (before.Parameters != after.Parameters) { reason = "Parameter/schedule data changed."; return false; }
        // A replacement must preserve the exact geometric port pair, not just owner.
        if (replacements.Any(p => p.Key.Ports != p.Value.Ports || !before.Connections.Contains(p.Key)))
        { reason = "Unverified outer-port replacement."; return false; }
        var expected = before.Connections.Select(c => replacements.TryGetValue(c, out var next) ? next : c)
            .OrderBy(c => c.OwnerId).ThenBy(c => c.Ports, StringComparer.Ordinal).ToArray();
        var actual = after.Connections.OrderBy(c => c.OwnerId).ThenBy(c => c.Ports, StringComparer.Ordinal).ToArray();
        if (!expected.SequenceEqual(actual)) { reason = "Outer physical connectivity changed beyond the verified exact-port handoff."; return false; }
        reason = "Verified unchanged geometry, native type, parameters and outer physical connectivity."; return true;
    }
}
