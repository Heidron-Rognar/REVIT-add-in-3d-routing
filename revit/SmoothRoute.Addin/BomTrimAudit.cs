using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

namespace SmoothRoute;

// Per-straight model audit. A retained fitting/neighbor must keep geometry,
// parameters and every outer link, with only exact-port run-ID handoffs allowed.
internal sealed class BomTrimAudit
{
    internal const string TransactionName = "SmoothRoute — Split With Gap";
    private readonly Document _document;
    private readonly long _viewId;
    private readonly HashSet<long> _modified = new(), _added = new(), _deleted = new();
    private readonly Dictionary<long, BomTrimState?> _before = new();
    private readonly Dictionary<long, string> _stateNotes = new();
    private readonly Dictionary<long, Dictionary<BomTrimLink, BomTrimLink>> _replacements = new();
    public HashSet<long> AllowedModified { get; } = new();
    public HashSet<long> AllowedAdded { get; } = new();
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
    public BomTrimLink CaptureConnection(Connector runPort, Connector neighborPort)
    {
        var neighbor = neighborPort.Owner;
        TrackUnchanged(neighbor);
        if (!_before.TryGetValue(neighbor.Id.Value, out var state) || state is null)
            throw new InvalidOperationException($"Cannot verify neighbor {neighbor.Id} before splitting its straight-run connection.");
        var link = new BomTrimLink(runPort.Owner.Id.Value, BomTrimStateReader.LinkPorts(neighborPort, runPort));
        if (!state.Connections.Contains(link)) throw new InvalidOperationException("Outer connection does not match its before-snapshot.");
        return link;
    }
    public void ExpectReplacement(long neighborId, BomTrimLink before, long newRunId)
    {
        if (!_before.TryGetValue(neighborId, out var state) || state is null || !state.Connections.Contains(before))
            throw new InvalidOperationException("No verified before-state for an outer-port handoff.");
        if (before.OwnerId == newRunId) return;
        if (!_replacements.TryGetValue(neighborId, out var links)) _replacements[neighborId] = links = new();
        links.Add(before, before with { OwnerId = newRunId });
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
        if (AllowedModified.Contains(id) || AllowedAdded.Contains(id)) return false;
        var element = _document.GetElement(new ElementId(id));
        if (element is null) { _stateNotes[id] = "Modified element is unavailable."; return true; }
        if (element is MEPSystem) return false; // model-pass network bookkeeping
        if (_before.TryGetValue(id, out var before))
        {
            BomTrimStateReader.TryRead(element, out var after, out var readReason);
            var replacements = _replacements.TryGetValue(id, out var links) ? links : new Dictionary<BomTrimLink, BomTrimLink>();
            var same = BomTrimStateCheck.Unchanged(before, after, replacements, out var reason);
            _stateNotes[id] = after is null ? readReason : reason;
            return !same;
        }
        // Preserve the original guard for uncaptured model/annotation objects.
        return element is DatumPlane || element.Category?.CategoryType is CategoryType.Model or CategoryType.Annotation;
    }
    public void Validate()
    {
        const string phase = "straight-run split with gap";
        if (!_observed && RequiresObservation) throw new InvalidOperationException("Could not audit the committed " + phase + ".");
        var unexpected = _deleted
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
