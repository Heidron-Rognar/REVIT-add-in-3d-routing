using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

namespace SmoothRoute;

// Audit model mutations separately from optional yellow view graphics. An event
// ID is a reason to inspect state, not proof that an unchanged neighbor was moved.
internal sealed class BomTrimAudit
{
    internal const string TransactionName = "SmoothRoute — Floor BOM Trim";
    internal const string GraphicsTransactionName = "SmoothRoute — Yellow MEP review";
    private readonly Document _document;
    private readonly long _viewId;
    private readonly bool _graphicsOnly;
    private readonly HashSet<long> _modified = new(), _added = new(), _deleted = new();
    private readonly Dictionary<long, BomTrimState?> _before = new();
    private readonly Dictionary<long, string> _stateNotes = new();
    public Dictionary<long, long> RetainedRunIds { get; } = new();
    public HashSet<long> AllowedModified { get; } = new();
    public HashSet<long> AllowedAdded { get; } = new();
    public HashSet<long> AllowedDeleted { get; } = new();
    public bool RequiresObservation { get; set; }
    private bool _observed;
    public BomTrimAudit(Document document, View view, bool graphicsOnly = false)
    {
        _document = document; _viewId = view.Id.Value; _graphicsOnly = graphicsOnly;
        // Only the isolated yellow pass intentionally writes this view.
        if (graphicsOnly) AllowedModified.Add(_viewId);
    }
    public void TrackUnchanged(Element element)
    {
        if (_before.ContainsKey(element.Id.Value) || _before.Count >= 2048) return;
        BomTrimStateReader.TryRead(element, out var state, out var reason);
        _before[element.Id.Value] = state; _stateNotes[element.Id.Value] = reason;
    }
    public void TrackNeighbors(BomTrimSnapshot plan)
    {
        var remaining = 50000;
        foreach (var item in plan.Items.Where(i => i.Action != BomTrimAction.Review))
        {
            var element = _document.GetElement(new ElementId(item.Id));
            var manager = element is MEPCurve curve ? curve.ConnectorManager : (element as FamilyInstance)?.MEPModel?.ConnectorManager;
            if (manager is null) continue;
            foreach (Connector connector in manager.Connectors)
            {
                if (--remaining < 0 || _before.Count >= 2048) return; // untracked IDs remain strict/rejected
                if (connector.ConnectorType == ConnectorType.Logical) continue;
                foreach (Connector other in connector.AllRefs)
                {
                    if (--remaining < 0) return;
                    if (other.Owner.Id != element!.Id && other.Owner is FamilyInstance && !BomTrimReader.Protected(other.Owner)) TrackUnchanged(other.Owner);
                }
            }
        }
    }
    public void Changed(object? sender, DocumentChangedEventArgs e)
    {
        var name = _graphicsOnly ? GraphicsTransactionName : TransactionName;
        if (!e.GetDocument().Equals(_document) || !e.GetTransactionNames().Contains(name)) return;
        _observed = true;
        _modified.UnionWith(e.GetModifiedElementIds().Select(id => id.Value));
        _added.UnionWith(e.GetAddedElementIds().Select(id => id.Value));
        _deleted.UnionWith(e.GetDeletedElementIds().Select(id => id.Value));
    }
    private bool UnexpectedModification(long id)
    {
        if (AllowedModified.Contains(id) || AllowedAdded.Contains(id) || AllowedDeleted.Contains(id)) return false;
        var element = _document.GetElement(new ElementId(id));
        if (element is null) { _stateNotes[id] = "Modified element is unavailable."; return true; }
        if (!_graphicsOnly && element is MEPSystem) return false; // model-pass network bookkeeping
        if (_before.TryGetValue(id, out var before))
        {
            BomTrimStateReader.TryRead(element, out var after, out var readReason);
            var same = BomTrimStateCheck.Unchanged(before, after, RetainedRunIds, out var reason);
            _stateNotes[id] = after is null ? readReason : reason;
            return !same;
        }
        // Preserve the original guard for uncaptured model/annotation objects.
        return _graphicsOnly || element is DatumPlane || element.Category?.CategoryType is CategoryType.Model or CategoryType.Annotation;
    }
    public void Validate()
    {
        var phase = _graphicsOnly ? "yellow-review pass" : "MEP cut";
        if (!_observed && RequiresObservation) throw new InvalidOperationException("Could not audit the committed " + phase + ".");
        var unexpected = _deleted.Where(id => !AllowedDeleted.Contains(id))
            .Concat(_added.Where(id => !AllowedAdded.Contains(id) && (_graphicsOnly || _document.GetElement(new ElementId(id)) is not MEPSystem)))
            .Concat(_modified.Where(UnexpectedModification)).Distinct().Take(20).ToArray();
        if (unexpected.Length == 0) return;
        string Describe(long id)
        {
            var kind = _deleted.Contains(id) ? "deleted" : _added.Contains(id) ? "added" : "modified";
            var element = _document.GetElement(new ElementId(id));
            var note = _stateNotes.TryGetValue(id, out var reason) ? "; " + reason : "";
            return $"{id} [{kind}; {element?.Category?.Name ?? "uncategorized"}; {element?.Name ?? "unavailable"}; CLR={element?.GetType().FullName ?? "unavailable"}; ownerView={element?.OwnerViewId.Value.ToString() ?? "unavailable"}{note}]";
        }
        throw new InvalidOperationException($"Unexpected changes in {phase} (active view {_viewId}): " + string.Join("; ", unexpected.Select(Describe)) +
            ". No unknown added object, changed retained geometry, changed schedule data or unapproved deletion is automatically allowed. Copy this diagnostic for review.");
    }
}
