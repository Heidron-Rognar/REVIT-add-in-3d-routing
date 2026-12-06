namespace SmoothRoute;

// Plain snapshots: UI and grouping code never read the Revit document. The caller
// supplies only members of the explicitly chosen connected-system or System Type scope.
public sealed record SystemFamilyMember(long ElementId, long TypeId, string Category, string Family, string Type, string Size = SystemFamilySize.Unknown);
public readonly record struct SystemFamilyKey(long TypeId, string Size);
public sealed record SystemFamilyGroup(long TypeId, string Category, string Family, string Type, IReadOnlyList<long> ElementIds, string Size = SystemFamilySize.Unknown)
{
    public int Count => ElementIds.Count;
    public SystemFamilyKey Key => new(TypeId, Size);
}

public static class SystemFamilyInventory
{
    public static bool HasSystemType(long selectedTypeId, IEnumerable<long> assignedTypeIds) => assignedTypeIds.Contains(selectedTypeId);

    public static bool MatchesFamily(SystemFamilyGroup group, string? category, string? family) =>
        (category is null || group.Category.Equals(category, StringComparison.Ordinal)) &&
        (family is null || group.Family.Equals(family, StringComparison.Ordinal));

    public static IReadOnlyList<SystemFamilyGroup> Group(IEnumerable<SystemFamilyMember> members) => members
        .DistinctBy(m => m.ElementId)
        .GroupBy(m => new SystemFamilyKey(m.TypeId, m.Size))
        .Select(g => new SystemFamilyGroup(g.Key.TypeId, g.First().Category, g.First().Family, g.First().Type,
            g.Select(m => m.ElementId).OrderBy(id => id).ToArray(), g.Key.Size))
        .OrderBy(g => g.Category, StringComparer.OrdinalIgnoreCase)
        .ThenBy(g => g.Family, StringComparer.OrdinalIgnoreCase)
        .ThenBy(g => g.Type, StringComparer.OrdinalIgnoreCase)
        .ThenBy(g => g.TypeId).ThenBy(g => g.Size, StringComparer.Ordinal).ToArray();

    public static bool Matches(SystemFamilyGroup group, string search)
    {
        var text = group.Category + " " + group.Family + " " + group.Type + " " + group.Size;
        return search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .All(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<long> SelectedGroupIds(IEnumerable<SystemFamilyGroup> groups, IEnumerable<SystemFamilyKey> checkedKeys)
    {
        var keys = checkedKeys.ToHashSet();
        return groups.Where(g => keys.Contains(g.Key)).SelectMany(g => g.ElementIds).Distinct().OrderBy(id => id).ToArray();
    }

}
