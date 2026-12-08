namespace SmoothRoute;

public sealed record BomTrimLink(long OwnerId, string Ports);
// A connector port split in two on purpose. Profile = identity, shape, size, position and the
// port's own plane; Direction = only the flow axis. Revit flips the flow axis of a port when a
// run is attached to it, which moves nothing and resizes nothing, so the two are judged apart.
public sealed record BomTrimPort(string Profile, string Direction);
public sealed record BomTrimState(
    string RuntimeType, long TypeId, string Geometry, string Materials, string Parameters,
    IReadOnlyList<BomTrimLink> Connections, IReadOnlyList<BomTrimPort> Ports,
    // Optional raw geometry tokens, kept only where a failure must be explainable (the family
    // connector snapshot). Never compared: it exists to name the difference.
    IReadOnlyList<string>? Detail = null);

// Both outer connections survive a gap. Only a specific original port's run ID
// may be replaced by the new half's ID; never remap every link to an old run.
public static class BomTrimStateCheck
{
    public static bool Unchanged(BomTrimState? before, BomTrimState? after, IReadOnlyDictionary<BomTrimLink, BomTrimLink> replacements, out string reason)
    {
        reason = "No complete before/after state was available.";
        if (before is null || after is null) return false;
        if (before.RuntimeType != after.RuntimeType || before.TypeId != after.TypeId) { reason = "Native class/type changed."; return false; }
        if (before.Geometry != after.Geometry) { reason = "Geometry or placement changed: the retained element moved, or its solids/curves changed." + Diff(before.Detail, after.Detail); return false; }
        if (before.Materials != after.Materials) { reason = "Material takeoff state changed."; return false; }
        if (before.Parameters != after.Parameters) { reason = "Parameter/schedule data changed."; return false; }
        // Ports are compared as a multiset: Revit does not promise a stable connector order. The
        // opening, its size and its position must be identical; a flipped flow axis is tolerated
        // because attaching a run sets it and it moves nothing.
        var beforePorts = before.Ports.Select(p => p.Profile).OrderBy(t => t, StringComparer.Ordinal).ToArray();
        var afterPorts = after.Ports.Select(p => p.Profile).OrderBy(t => t, StringComparer.Ordinal).ToArray();
        if (!beforePorts.SequenceEqual(afterPorts))
        {
            reason = "A connector port changed (kind, shape, size or position). Before: " +
                Trim(beforePorts.Except(afterPorts, StringComparer.Ordinal).FirstOrDefault()) +
                " After: " + Trim(afterPorts.Except(beforePorts, StringComparer.Ordinal).FirstOrDefault());
            return false;
        }
        // A replacement must preserve the exact geometric port pair, not just owner.
        if (replacements.Any(p => p.Key.Ports != p.Value.Ports || !before.Connections.Contains(p.Key)))
        { reason = "Unverified outer-port replacement."; return false; }
        var expected = before.Connections.Select(c => replacements.TryGetValue(c, out var next) ? next : c)
            .OrderBy(c => c.OwnerId).ThenBy(c => c.Ports, StringComparer.Ordinal).ToArray();
        var actual = after.Connections.OrderBy(c => c.OwnerId).ThenBy(c => c.Ports, StringComparer.Ordinal).ToArray();
        if (!expected.SequenceEqual(actual)) { reason = "Outer physical connectivity changed beyond the verified exact-port handoff."; return false; }
        reason = "Verified unchanged geometry, native type, parameters, ports and outer physical connectivity."; return true;
    }

    // Names what actually differs when both sides kept their raw tokens: bounded and truncated,
    // so the dialog stays readable but the cause is not a guess.
    private static string Diff(IReadOnlyList<string>? before, IReadOnlyList<string>? after)
    {
        if (before is null || after is null) return string.Empty;
        var gone = before.Except(after, StringComparer.Ordinal).Take(3).ToArray();
        var added = after.Except(before, StringComparer.Ordinal).Take(3).ToArray();
        if (gone.Length == 0 && added.Length == 0) return " The token sets match, so a duplicate token changed count.";
        return " Gone: " + Describe(gone) + ". New: " + Describe(added) + ".";
    }

    private static string Describe(string[] tokens) => tokens.Length == 0 ? "none" : string.Join(" | ", tokens.Select(Trim));

    private static string Trim(string? token) => token is null ? "absent" : token.Length <= 140 ? token : token.Substring(0, 140) + "...";
}
