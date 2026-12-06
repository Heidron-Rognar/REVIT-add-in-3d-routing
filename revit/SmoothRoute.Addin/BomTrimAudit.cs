using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

namespace SmoothRoute;

// Additional fail-closed guard for automatic joins, hosts and constraints. Delete's
// returned IDs alone cannot detect a retained wall/neighbor being modified by Revit.
internal sealed class BomTrimAudit
{
    internal const string TransactionName = "SmoothRoute — Floor BOM Trim";
    private readonly Document _document;
    private readonly HashSet<long> _modified = new(), _added = new(), _deleted = new();
    public HashSet<long> AllowedModified { get; } = new();
    public HashSet<long> AllowedAdded { get; } = new();
    public HashSet<long> AllowedDeleted { get; } = new();
    private bool _observed;
    public BomTrimAudit(Document document, View view)
    {
        _document = document; AllowedModified.Add(view.Id.Value); // yellow overrides only
    }
    public void Changed(object? sender, DocumentChangedEventArgs e)
    {
        if (!e.GetDocument().Equals(_document) || !e.GetTransactionNames().Contains(TransactionName)) return;
        _observed = true;
        _modified.UnionWith(e.GetModifiedElementIds().Select(id => id.Value));
        _added.UnionWith(e.GetAddedElementIds().Select(id => id.Value));
        _deleted.UnionWith(e.GetDeletedElementIds().Select(id => id.Value));
    }
    public void Validate()
    {
        if (!_observed) throw new InvalidOperationException("Could not audit the committed cut; the entire cut has been rolled back.");
        var unexpected = _deleted.Where(id => !AllowedDeleted.Contains(id))
            .Concat(_added.Where(id => !AllowedAdded.Contains(id) && _document.GetElement(new ElementId(id)) is not MEPSystem))
            .Concat(_modified.Where(id => !AllowedModified.Contains(id) && !AllowedAdded.Contains(id) && !AllowedDeleted.Contains(id))
                .Where(id =>
                {
                    var element = _document.GetElement(new ElementId(id));
                    // Native system bookkeeping may change after a network split.
                    // Unrelated physical elements, datums and annotations may not.
                    return element is not null && element is not MEPSystem &&
                        (element is DatumPlane || element.Category?.CategoryType is CategoryType.Model or CategoryType.Annotation);
                })).Distinct().Take(20).ToArray();
        if (unexpected.Length > 0)
        {
            string Describe(long id)
            {
                var kind = _deleted.Contains(id) ? "deleted" : _added.Contains(id) ? "added" : "modified";
                var element = _document.GetElement(new ElementId(id));
                return $"{id} [{kind}; {element?.Category?.Name ?? "unknown category"}; {element?.Name ?? "element unavailable"}]";
            }
            throw new InvalidOperationException("Revit changed unexpected elements/dependencies: " + string.Join("; ", unexpected.Select(Describe)) +
                ". The entire MEP cut was rolled back; no cut or yellow overrides were saved. Copy these IDs/categories for diagnosis. The MEP-only scope does not bypass dependency protection.");
        }
    }
}
