namespace SmoothRoute;

// Plain snapshots: UI and grouping code never read the Revit document. The caller
// supplies only members of the explicitly chosen connected-system or System Type scope.
public sealed record SystemFamilyMember(long ElementId, long TypeId, string Category, string Family, string Type);
public sealed record SystemFamilyGroup(long TypeId, string Category, string Family, string Type, IReadOnlyList<long> ElementIds)
{
    public int Count => ElementIds.Count;
}

public static class SystemFamilyInventory
{
    public static bool HasSystemType(long selectedTypeId, IEnumerable<long> assignedTypeIds) => assignedTypeIds.Contains(selectedTypeId);

    public static bool MatchesFamily(SystemFamilyGroup group, string? category, string? family) =>
        (category is null || group.Category.Equals(category, StringComparison.Ordinal)) &&
        (family is null || group.Family.Equals(family, StringComparison.Ordinal));

    public static IReadOnlyList<SystemFamilyGroup> Group(IEnumerable<SystemFamilyMember> members) => members
        .DistinctBy(m => m.ElementId)
        .GroupBy(m => m.TypeId)
        .Select(g => new SystemFamilyGroup(g.Key, g.First().Category, g.First().Family, g.First().Type,
            g.Select(m => m.ElementId).OrderBy(id => id).ToArray()))
        .OrderBy(g => g.Category, StringComparer.OrdinalIgnoreCase)
        .ThenBy(g => g.Family, StringComparer.OrdinalIgnoreCase)
        .ThenBy(g => g.Type, StringComparer.OrdinalIgnoreCase)
        .ThenBy(g => g.TypeId).ToArray();

    public static bool Matches(SystemFamilyGroup group, string search)
    {
        var text = group.Category + " " + group.Family + " " + group.Type;
        return search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .All(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<long> SelectedIds(IEnumerable<SystemFamilyGroup> groups, IEnumerable<long> checkedTypeIds)
    {
        var types = checkedTypeIds.ToHashSet();
        return groups.Where(g => types.Contains(g.TypeId)).SelectMany(g => g.ElementIds).Distinct().OrderBy(id => id).ToArray();
    }
}
