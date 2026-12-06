using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

namespace SmoothRoute;

// Per-straight model audit. A retained fitting/neighbor must keep geometry,
// parameters and every link except the exact ports explicitly released from this run.
internal sealed class BomTrimAudit
{
    internal const string TransactionName = "SmoothRoute — Floor BOM Trim";
    private readonly Document _document;
    private readonly long _viewId;
    private readonly HashSet<long> _modified = new(), _added = new(), _deleted = new();
    private readonly Dictionary<long, BomTrimState?> _before = new();
    private readonly Dictionary<long, string> _stateNotes = new();
    public Dictionary<long, long> RetainedRunIds { get; } = new();
    private readonly Dictionary<long, HashSet<BomTrimLink>> _released = new();
    public HashSet<long> AllowedModified { get; } = new();
    public HashSet<long> AllowedAdded { get; } = new();
    public HashSet<long> AllowedDeleted { get; } = new();
    public bool RequiresObservation { get; set; }
    private bool _observed;
    public BomTrimAudit(Document document, View view)
    {
        _document = document; _viewId = view.Id.Value;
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
                    if (other.Owner.Id != element!.Id && other.Owner is (FamilyInstance or MEPCurve)) TrackUnchanged(other.Owner);
                }
            }
        }
    }
    public void ExpectDisconnection(Connector runPort, Connector neighborPort)
    {
        var neighbor = neighborPort.Owner;
        TrackUnchanged(neighbor);
        if (!_before.TryGetValue(neighbor.Id.Value, out var state) || state is null)
            throw new InvalidOperationException($"Cannot verify neighbor {neighbor.Id} before releasing its straight-run connection.");
        var link = new BomTrimLink(runPort.Owner.Id.Value, BomTrimStateReader.LinkPorts(neighborPort, runPort));
        if (!state.Connections.Contains(link)) throw new InvalidOperationException("The connection to be released does not match its before-snapshot.");
        if (!_released.TryGetValue(neighbor.Id.Value, out var links)) _released[neighbor.Id.Value] = links = new();
        links.Add(link);
    }
    public void Changed(object? sender, DocumentChangedEventArgs e)
    {
        if (!e.GetDocument().Equals(_document) || !e.GetTransactionNames().Contains(TransactionName)) return;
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
        if (element is MEPSystem) return false; // model-pass network bookkeeping
        if (_before.TryGetValue(id, out var before))
        {
            BomTrimStateReader.TryRead(element, out var after, out var readReason);
            _released.TryGetValue(id, out var released);
            var same = BomTrimStateCheck.Unchanged(before, after, RetainedRunIds, out var reason, released);
            _stateNotes[id] = after is null ? readReason : reason;
            return !same;
        }
        // Preserve the original guard for uncaptured model/annotation objects.
        return element is DatumPlane || element.Category?.CategoryType is CategoryType.Model or CategoryType.Annotation;
    }
    public void Validate()
    {
        const string phase = "straight-run cut";
        if (!_observed && RequiresObservation) throw new InvalidOperationException("Could not audit the committed " + phase + ".");
        var unexpected = _deleted.Where(id => !AllowedDeleted.Contains(id))
            .Concat(_added.Where(id => !AllowedAdded.Contains(id) && _document.GetElement(new ElementId(id)) is not MEPSystem))
            .Concat(_modified.Concat(_before.Keys).Distinct().Where(UnexpectedModification)).Distinct().Take(20).ToArray();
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
