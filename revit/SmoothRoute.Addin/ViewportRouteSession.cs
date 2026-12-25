using System.Diagnostics;
using System.Windows.Interop;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace SmoothRoute;

// Everything the suggestion panel needs to re-plan without another pick: the proposals, both
// terminal sets per side (end and middle, so the chosen connection type can be honoured), the
// fitting count the user asked for (null = any) and the clearance field the routes were
// checked against, so a re-plan cannot quietly lose the clash check.
internal sealed record ViewportSuggestionSetup(IReadOnlyList<SuggestionOption> Options,
    IReadOnlyList<RouteTerminal> StartEnds, IReadOnlyList<RouteTerminal> StartMiddles,
    IReadOnlyList<RouteTerminal> EndEnds, IReadOnlyList<RouteTerminal> EndMiddles,
    IRouteSource? StartEndSource, IRouteSource? StartMiddleSource,
    bool StartIsEnd, bool EndIsEnd, int? Fittings, SuggestionBends Bends, double MinimumSegmentMm, string Note,
    RouteClearanceField? Clearance, IReadOnlyList<int>? AvailableElbows = null,
    SuggestedRun? StartRun = null, SuggestedRun? TargetRun = null);

internal sealed class ViewportRouteSession : IExternalEventHandler
{
    public static ViewportRouteSession? Current { get; private set; }
    private readonly UIApplication _application;
    private readonly Document _document;
    private readonly ElementId _viewId;
    private IRouteSource? _source;
    private RouteOptions _options;
    private readonly List<RouteSizeSpec> _legSizes = new();
    private RouteDestination? _destination;
    private readonly RouteCommitFeedback _commitFeedback = new();
    private RerouteRun? _reroute;
    private bool _liveDimensions = true, _keepDimensions;
    private RouteSizeSpec CurrentSize => _options.SizeFor(!_usesWidthAndHeight);
    private OpenEndSizing? StartSizing => (_source as IExtendableRun)?.Sizing ?? (_source as FamilyConnectorSource)?.Sizing ?? (_source as MidPipeConnection)?.Sizing;
    // Pipe ends and tees take another size whichever way the first leg leaves; other sources must start straight.
    private bool CanResizeAtTurn => _source is ExistingPipeConnection or MidPipeConnection;
    private bool _nearbyEnabled = true, _nearbyTakeoff, _nearbyLimited;
    private IReadOnlyList<NearbySnapChoice> _nearbyChoices = Array.Empty<NearbySnapChoice>();
    private IReadOnlyList<SuggestionOption> _suggestions = Array.Empty<SuggestionOption>();
    private IReadOnlyList<RouteTerminal> _suggestionStartEnds = Array.Empty<RouteTerminal>();
    private IReadOnlyList<RouteTerminal> _suggestionStartMiddles = Array.Empty<RouteTerminal>();
    private IReadOnlyList<RouteTerminal> _suggestionEndEnds = Array.Empty<RouteTerminal>();
    private IReadOnlyList<RouteTerminal> _suggestionEndMiddles = Array.Empty<RouteTerminal>();
    private bool _suggestionStartIsEnd, _suggestionEndIsEnd;
    private RouteClearanceField? _suggestionClearance;
    private int? _suggestionFittings;
    private SuggestionBends _suggestionBends = SuggestionBends.Both;
    private double _suggestionMinimumMm = 100;
    private double _draftMinimumMm = 3;
    private IRouteSource? _suggestionStartEndSource;
    private IRouteSource? _suggestionStartMiddleSource;
    private SuggestedRun? _suggestionStartRun;
    private SuggestedRun? _suggestionTargetRun;
    private string _suggestionNotice = "";
    private string _suggestionNote = "";
    private string _suggestionContentNote = "";
    private ElementId? _suggestionTargetId;
    private bool _suggestionTargetIsEnd;
    private bool _suggestionTakeoff;
    private int _suggestionIndex;
    private int _nearbyIndex;
    private long _nearbySearchAfter;
    private string? _nearbyPinnedKey;
    private ScreenPosition? _nearbyPinnedAt, _nearbySearchPointer;
    private RoutePoint? _nearbyCursor;
    private string _nearbyError = "";
    private NearbySnapChoice? Highlighted => _nearbyChoices.Count > _nearbyIndex ? _nearbyChoices[_nearbyIndex] : null;
    private ViewportRouteDraft _draft;
    private readonly RoutePreviewServer _server;
    private readonly ViewportRouteOverlay _overlay;
    private readonly ViewportRecoveryWindow _recoveryWindow;
    private readonly Queue<ViewportRequest> _requests = new();
    private readonly ExternalEvent _event;
    private readonly DispatcherTimer _timer;
    private ScreenPosition? _pointer;
    private RoutePoint? _lastCandidate;
    private bool _lastCandidateValid;
    private RoutePreviewSeverity _lastCandidateSeverity;
    private bool _usesWidthAndHeight;
    private bool _typeHasElbow = true;
    private bool _typeHasUnion = true;
    private bool _typeHasJunction = true;
    private bool _dirty = true;
    private bool _navigating;
    private bool _stopped;
    private bool _executing;
    private bool _elevationSnapEnabled = true;
    private bool _slopeEnabled;
    private double _slopePercent;
    private long _lastCheck;
    private RoutePoint? _lastViewDirection;
    private bool _hasSyncedView;
    private string _message = "Click the model area to place the first point. Create real pipes commits clicked points immediately; no extra confirmation.";

    private ViewportRouteSession(UIApplication application, RouteOptions options, XYZ start,
        IRouteSource? source = null, ViewportSuggestionSetup? suggestions = null, ViewportPlane initialPlane = ViewportPlane.XY)
    {
        _application = application; _document = application.ActiveUIDocument.Document;
        _viewId = _document.ActiveView.Id; _source = source;
        _suggestions = suggestions?.Options ?? Array.Empty<SuggestionOption>();
        _suggestionStartEnds = suggestions?.StartEnds ?? Array.Empty<RouteTerminal>();
        _suggestionStartMiddles = suggestions?.StartMiddles ?? Array.Empty<RouteTerminal>();
        _suggestionEndEnds = suggestions?.EndEnds ?? Array.Empty<RouteTerminal>();
        _suggestionEndMiddles = suggestions?.EndMiddles ?? Array.Empty<RouteTerminal>();
        _suggestionStartIsEnd = suggestions?.StartIsEnd ?? true;
        _suggestionEndIsEnd = suggestions?.EndIsEnd ?? true;
        _suggestionClearance = suggestions?.Clearance;
        _suggestionFittings = suggestions?.Fittings;
        _suggestionBends = suggestions?.Bends ?? SuggestionBends.Both;
        _suggestionMinimumMm = suggestions?.MinimumSegmentMm ?? 100;
        _suggestionStartEndSource = suggestions?.StartEndSource;
        _suggestionStartMiddleSource = suggestions?.StartMiddleSource;
        _suggestionStartRun = suggestions?.StartRun;
        _suggestionTargetRun = suggestions?.TargetRun;
        _suggestionNote = suggestions?.Note ?? "";
        _suggestionContentNote = suggestions is null
            ? ""
            : SuggestionContent.Describe(_document, options.TypeId, options.CategoryName, _suggestionBends);
        _options = options;
        var minimum = Math.Max(3, application.Application.ShortCurveTolerance * 304.8 * 1.01);
        _draftMinimumMm = minimum;
        RefreshTypeFeasibility();
        _draft = new ViewportRouteDraft(Mm(start), source?.DraftOutward is { } outward ? Direction(outward) : null, minimum,
            awaitingAnchor: source is null, branchAxis: source?.PerpendicularAxis is { } axis ? Direction(axis) : null,
            allow45Branch: source?.Allows45Branch == true, initialPlane: initialPlane);
        if (source is null) _message = initialPlane == ViewportPlane.XY
            ? "Click the START point on the level + offset XY plane. No connection or model elements are created yet."
            : $"Click the START point on the {ViewportPlanes.ShortName(initialPlane)} plane. No connection or model elements are created yet.";
        else if (source.PerpendicularAxis is not null) _message = source.CommitDescription + (source.Allows45Branch
            ? " First segment snaps to 45° (wye/lateral) or 90° (tee) to the main. " + (source as MidPipeConnection)?.WyeHint + " No main edits occur during preview."
            : " First segment must be perpendicular (90°). No main edits occur during preview.");
        else if (source is FamilyConnectorSource) _message = source.CommitDescription + " The first segment is locked to the connector's outward arrow; nothing connects until Create.";
        else if (source is ExistingPipeConnection { ContentHint.Length: > 0 } existing)
            _message = source.CommitDescription + " " + existing.ContentHint;   // say it before drawing, not after Create fails
        _server = new RoutePreviewServer(_document, _viewId);
        _overlay = new ViewportRouteOverlay(Enqueue, application.MainWindowHandle, source is not null, options.IsPipe, options.IsConduit,
            suggestions: _suggestions.Count > 0
                ? new ViewportSuggestionModes(_suggestionStartEndSource is not null, _suggestionStartMiddleSource is not null,
                    _suggestionEndEnds.Count > 0, _suggestionEndMiddles.Count > 0, _suggestionStartIsEnd, _suggestionEndIsEnd,
                    suggestions?.AvailableElbows)
                : null); _overlay.PointerChanged += PointerChanged;
        _recoveryWindow = new ViewportRecoveryWindow(Enqueue);
        _ = new WindowInteropHelper(_overlay) { Owner = application.MainWindowHandle };
        _ = new WindowInteropHelper(_recoveryWindow) { Owner = application.MainWindowHandle };
        _event = ExternalEvent.Create(this);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += Tick;
    }

    public static void Start(UIApplication application, IRouteSource source)
    {
        var options = new RouteOptions(source.IsPipe, source.TypeId, source.SystemTypeId, source.LevelId, source.ElevationMm,
            source.DiameterMm, source.WidthMm, source.HeightMm, null, IsConduit: source.IsConduit);
        StartSession(application, options, source.Origin, source);
    }

    public static void Start(UIApplication application, FamilyConnectorPick pick, RouteOptions options) =>
        Start(application, FamilyConnectorSource.Create(application.ActiveUIDocument.Document, pick, options));

    // Suggestion routing: the route is pre-filled from a generated proposal and the panel
    // cycles through the alternatives. Create still uses the normal source/destination
    // verification, so nothing is trusted just because the engine proposed it.
    public static void StartSuggestions(UIApplication application, IRouteSource source, SuggestedRun target,
        ViewportSuggestionSetup setup)
    {
        if (setup.Options.Count == 0)
            throw new ArgumentException("No suggestion could be generated for these two runs.");
        var routeOptions = new RouteOptions(source.IsPipe, source.TypeId, source.SystemTypeId, source.LevelId, source.ElevationMm,
            source.DiameterMm, source.WidthMm, source.HeightMm, null, IsConduit: source.IsConduit);
        StartSession(application, routeOptions, source.Origin, source, target, setup);
    }

    public static void StartReroute(UIApplication application, RerouteRun reroute)
    {
        if (Current is not null) throw new InvalidOperationException("A 3D routing session is already active.");
        var options = reroute.ToOptions();
        StartSession(application, options, reroute.StartPoint, initialPlane: ViewportPlane.XY, reroute: reroute);
    }

    public static void StartNew(UIApplication application, RouteOptions options)
    {
        if (Current is not null) throw new InvalidOperationException("A 3D routing session is already active.");
        var uiDocument = application.ActiveUIDocument;
        var document = uiDocument.Document;
        var level = document.GetElement(options.LevelId) as Level
            ?? throw new ArgumentException("The selected reference level is no longer available.");
        var elevation = level.ProjectElevation * 304.8 + options.ElevationMm;
        if (uiDocument.ActiveView is not View3D { IsPerspective: false } view)
            throw new ArgumentException("Open an orthographic 3D view first.");
        var uiView = uiDocument.GetOpenUIViews().FirstOrDefault(v => v.ViewId == view.Id)
            ?? throw new InvalidOperationException("The active 3D view is not open.");
        var corners = uiView.GetZoomCorners();
        var lower = Mm(corners[0]); var upper = Mm(corners[1]);
        var viewDir = Direction(view.ViewDirection);
        var startPlane = ViewportPlanes.BestFacingPlane(viewDir, ViewportPlane.XY);
        var startOrigin = startPlane == ViewportPlane.XY
            ? new RoutePoint(0, 0, elevation)
            : ViewportGeometry.Scale(ViewportGeometry.Add(lower, upper), 0.5);
        // Seed only the visual grid at the screen centre on the active facing plane. This is NOT
        // a clicked anchor, native work plane, model element, connection or route segment.
        if (!ViewportGeometry.TryProject(new ScreenPosition(1, 1), new ScreenBounds(0, 0, 2, 2),
            lower, upper, Direction(view.RightDirection), Direction(view.UpDirection),
            viewDir, startOrigin, startPlane, out var seed, out _))
            throw new ArgumentException("The starting working plane is edge-on or cannot be projected. Orbit Revit to an orthographic 3D view, then start 3D Routing → New route again. No session was started.");
        StartSession(application, options, Feet(seed), initialPlane: startPlane);
    }

    private static void StartSession(UIApplication application, RouteOptions options, XYZ start, IRouteSource? source = null,
        SuggestedRun? target = null, ViewportSuggestionSetup? suggestions = null, ViewportPlane initialPlane = ViewportPlane.XY, RerouteRun? reroute = null)
    {
        if (Current is not null) throw new InvalidOperationException("A 3D routing session is already active.");
        RouteDefaults.Remember(options); // later dialog-free equipment picks reuse this type/system
        if (!XYZ.IsWithinLengthLimits(start)) throw new ArgumentException("The route start is outside Revit's model coordinate limits.");
        var session = new ViewportRouteSession(application, options, start, source, suggestions, initialPlane);
        session._reroute = reroute;
        if (reroute is not null)
        {
            if (session._draft.AwaitingAnchor)
                session._draft.Accept(session._draft.Anchor);
            session._message = $"Reroute mode: replacing run {reroute.ElementId}. Draw intermediate points, then Create — the end will snap to the original run end.";
        }
        Current = session;
        if (target is not null && suggestions is { Options.Count: > 0 })
        {
            session._suggestionTargetId = target.RunId;
            session._suggestionTargetIsEnd = suggestions.EndIsEnd;   // the mode the user chose, not the pick position
            session._suggestionTakeoff = target.Takeoff;
            session.AdoptSuggestion(1);
        }
        try
        {
            session._server.Register();
            application.ViewActivated += session.ViewActivated;
            application.Application.DocumentClosing += session.DocumentClosing;
            session.Execute(application);
            if (!session._stopped) session._timer.Start();
        }
        catch { session.StopInApi(false); throw; }
    }

    // Called only from a Revit command/external event, including while navigation is
    // suspended. Refresh labels without resuming input or discarding the route draft.
    public void LabelsDisplayChangedInApi()
    {
        if (_stopped) return;
        _overlay.SetLabelVisibility(RouteAnnotationDisplay.Visible);
        _overlay.SetLabelTextColor(RouteAnnotationDisplay.TextColor);
        _server.Update(Preview(_lastCandidate, _lastCandidateValid), Dimensions(_lastCandidate, _lastCandidateValid));
        _dirty = true;
    }

    public void ResumeInApi(UIApplication application)
    {
        Enqueue(new ViewportRequest(ViewportOperation.Resume)); Execute(application);
    }
    public string GetName() => "SmoothRoute 3D viewport route preview and commit";

    private (IReadOnlyList<RouteTerminal> Starts, IReadOnlyList<RouteTerminal> Ends) ActiveSuggestionTerminals()
    {
        var starts = _suggestionStartIsEnd ? _suggestionStartEnds : _suggestionStartMiddles;
        var ends = _suggestionEndIsEnd
            ? _suggestionEndEnds
            : (_suggestionTargetRun?.MiddleTerminalsWithAligned(starts) ?? _suggestionEndMiddles);
        return (starts, ends);
    }

    private bool CanConnectSuggestion(SuggestionOption option)
    {
        if (_source is not { } source || _suggestionTargetId is not { } targetId ||
            _application.ActiveUIDocument is not { } uiDocument)
            return false;
        try
        {
            if (RouteGeometry.Distance(option.Route.Points[0], Mm(source.Origin)) > 1e-3) return false;
            if (!DuctRouteFrame.IsCompatible(
                    _suggestionStartRun?.ResolveDuctFrame(option.Route.Points[0], _suggestionStartIsEnd),
                    _suggestionTargetRun?.ResolveDuctFrame(option.Route.Points[^1], _suggestionTargetIsEnd),
                    option.Route.Points))
                return false;
            var (starts, ends) = ActiveSuggestionTerminals();
            if (option.StartIndex < starts.Count && option.EndIndex < ends.Count &&
                !ConduitRouteRules.IsCompatible(
                    _suggestionStartRun?.ConduitCapabilities, _suggestionStartIsEnd,
                    _suggestionTargetRun?.ConduitCapabilities, _suggestionTargetIsEnd,
                    starts[option.StartIndex].Outward, ends[option.EndIndex].Outward,
                    option.Route.Points))
                return false;
            source.ValidateDirection(Feet(option.Route.Points[1]));
            _ = RouteDestination.Capture(uiDocument, _options,
                Feet(option.Route.Points[^2]), targetId, Feet(option.Route.Points[^1]), _suggestionTakeoff,
                source.SourceId, endpoint: _suggestionTargetIsEnd);
            return true;
        }
        catch { return false; }
    }

    // Adopt one generated proposal: run it through the same validation as clicked points,
    // capture the real destination so Create still verifies it, and clear any stale draft
    // if every candidate is rejected.
    private void AdoptSuggestion(int index)
    {
        if (_suggestions.Count == 0 || _suggestionTargetId is not { } targetId) return;
        var (starts, ends) = ActiveSuggestionTerminals();
        var start = Math.Clamp(index, 1, _suggestions.Count);
        var lastError = "";
        for (var attempt = 0; attempt < _suggestions.Count; attempt++)
        {
            var position = (start - 1 + attempt) % _suggestions.Count + 1;
            var option = _suggestions[position - 1];
            try
            {
                if (!DuctRouteFrame.IsCompatible(
                        _suggestionStartRun?.ResolveDuctFrame(option.Route.Points[0], _suggestionStartIsEnd),
                        _suggestionTargetRun?.ResolveDuctFrame(option.Route.Points[^1], _suggestionTargetIsEnd),
                        option.Route.Points))
                    throw new ArgumentException("Rectangular duct cross-section orientation or bend plane is incompatible.");
                if (option.StartIndex < starts.Count && option.EndIndex < ends.Count &&
                    !ConduitRouteRules.IsCompatible(
                        _suggestionStartRun?.ConduitCapabilities, _suggestionStartIsEnd,
                        _suggestionTargetRun?.ConduitCapabilities, _suggestionTargetIsEnd,
                        starts[option.StartIndex].Outward, ends[option.EndIndex].Outward,
                        option.Route.Points))
                    throw new ArgumentException("Conduit fitting support (Bend/Coupling/Tee) is incompatible with this route.");
                _source?.ValidateDirection(Feet(option.Route.Points[1]));
                var destination = RouteDestination.Capture(_application.ActiveUIDocument, _options,
                    Feet(option.Route.Points[^2]), targetId, Feet(option.Route.Points[^1]), _suggestionTakeoff,
                    _source?.SourceId, endpoint: _suggestionTargetIsEnd);
                _draft.Replace(option.Route.Points);
                _legSizes.Clear();
                _legSizes.AddRange(Enumerable.Repeat(CurrentSize, option.Route.Points.Count - 1));
                _destination = destination;
                _suggestionIndex = position;
                _commitFeedback.Clear();
                var fittingsText = _suggestionFittings is { } asked ? asked.ToString() : "any";
                var settings = $"fittings {fittingsText}, {SuggestionRouting.BendsLabel(_suggestionBends)}";
                var notes = string.Join(" · ", new[] { _suggestionNote, _suggestionContentNote }.Where(note => note.Length > 0));
                _message = SuggestionSet.Describe(_suggestions, position) + " · " + settings +
                    (notes.Length > 0 ? " · " + notes : "") +
                    ". Preview only: Create builds it, Next suggestion cycles, Backspace removes the finish.";
                _dirty = true;
                return;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                _message = $"Suggestion {position} cannot be connected: {ex.Message} Trying the next one.";
            }
        }
        _suggestions = Array.Empty<SuggestionOption>();
        _suggestionIndex = 0;
        _destination = null;
        _lastCandidate = null; _lastCandidateValid = false;
        ResetDraft();
        _suggestionNotice = $"No candidate route could be connected ({lastError}). The draft was cleared.";
        _message = _suggestionNotice;
        _dirty = true;
    }

    // The panel's fitting count and bend mode re-plan strictly from the terminals the picks
    // produced, updating which elbow counts are enabled vs greyed out and clearing the draft
    // whenever the active settings cannot be satisfied.
    private void ReplanSuggestions(int? fittings, SuggestionBends bends, bool force = false)
    {
        var (starts, ends) = ActiveSuggestionTerminals();
        if (starts.Count == 0 || ends.Count == 0) return;
        if (!force && fittings == _suggestionFittings && bends == _suggestionBends && _suggestions.Count > 0)
            return;   // same request, same draft
        var startLead = SuggestionFitRoom.LeadMm(_suggestionMinimumMm, _options.IsConduit, _suggestionStartIsEnd);
        var endLead = SuggestionFitRoom.LeadMm(_suggestionMinimumMm, _options.IsConduit, _suggestionEndIsEnd);
        var plan = SuggestionSet.Plan(starts, ends, SuggestionRanking.FewestElbows, _suggestionMinimumMm,
            maxResults: 8, targetElbows: fittings, clearance: _suggestionClearance, bends: bends,
            startLeadMm: startLead, endLeadMm: endLead, accept: CanConnectSuggestion);
        if (plan.Options.Count == 0 && _options.IsConduit)
        {
            var tightLeg = SuggestionFitRoom.TightConduitLegMm(_options.DiameterMm);
            if (tightLeg < _suggestionMinimumMm - 1e-6)
            {
                var tightStart = SuggestionFitRoom.LeadMm(tightLeg, isConduit: true, _suggestionStartIsEnd);
                var tightEnd = SuggestionFitRoom.LeadMm(tightLeg, isConduit: true, _suggestionEndIsEnd);
                var tightPlan = SuggestionSet.Plan(starts, ends, SuggestionRanking.FewestElbows, tightLeg,
                    maxResults: 8, targetElbows: fittings, clearance: _suggestionClearance, bends: bends,
                    startLeadMm: tightStart, endLeadMm: tightEnd, accept: CanConnectSuggestion);
                if (tightPlan.Options.Count > 0 || tightPlan.ReachableElbows.Count > plan.ReachableElbows.Count)
                    plan = tightPlan;
            }
        }
        _suggestionFittings = fittings;
        _suggestionBends = bends;
        var startMiddleNote = _suggestionStartIsEnd || _suggestionStartRun is null ? "" : string.Join(" · ", new[]
        {
            SuggestionContent.DescribeTapStart(_document, _suggestionStartRun.RunId),
            SuggestionContent.DescribeDuctMiddle(_document, _suggestionStartRun.RunId)
        }.Where(note => note.Length > 0));
        var endMiddleNote = _suggestionEndIsEnd || _suggestionTargetRun is null
            ? ""
            : SuggestionContent.DescribeDuctMiddle(_document, _suggestionTargetRun.RunId);
        _suggestionContentNote = string.Join(" · ", new[]
        {
            SuggestionContent.Describe(_document, _options.TypeId, _options.CategoryName, bends),
            startMiddleNote,
            endMiddleNote
        }.Where(note => note.Length > 0));
        _overlay.UpdateSuggestionFittings(plan.ReachableElbows, fittings);
        if (plan.Options.Count == 0)
        {
            // Drop the previous proposal instead of leaving a route on screen that contradicts
            // the settings: neither bend angle nor elbow count falls back silently.
            _suggestions = Array.Empty<SuggestionOption>();
            _suggestionIndex = 0;
            _destination = null;
            _lastCandidate = null; _lastCandidateValid = false;
            ResetDraft();
            _suggestionNotice = plan.ReachableElbows.Count == 0 && bends == SuggestionBends.Only45
                ? "No route here uses 45° bends only, and 90° bends are strictly excluded while Bends is 45° only. The draft was cleared — change Bends or the connection mode."
                : plan.ReachableElbows.Count == 0 && bends == SuggestionBends.Only90
                    ? "No route here uses 90° bends only, and 45° bends are strictly excluded while Bends is 90° only. The draft was cleared — change Bends or the connection mode."
                    : plan.Note.Length > 0
                        ? $"No route matches these settings · {plan.Note}. The draft was cleared — pick an enabled elbow count or change the connection/bend settings."
                        : "No clash-free route matches the current connection type, fittings or bends. The draft was cleared, so nothing stale can be created.";
            _message = _suggestionNotice;
            _dirty = true;
            return;
        }
        _suggestionNotice = "";
        _suggestions = plan.Options;
        _suggestionNote = plan.Note;
        AdoptSuggestion(1);
    }

    // Panel: second run End <-> Middle. Only the terminal list and the destination mode change,
    // so the draft is simply re-planned against the same source.
    private void SwitchEndMode(bool isEnd)
    {
        if (isEnd == _suggestionEndIsEnd) return;
        var terminals = isEnd ? _suggestionEndEnds : _suggestionEndMiddles;
        if (terminals.Count == 0)
        {
            _suggestionNotice = $"The second run cannot be connected at its {(isEnd ? "end" : "middle")}. The draft is unchanged.";
            _dirty = true;
            return;
        }
        try
        {
            _suggestionEndIsEnd = isEnd;
            _suggestionTargetIsEnd = isEnd;
            _destination = null;
            _lastCandidate = null; _lastCandidateValid = false;
            ReplanSuggestions(_suggestionFittings, _suggestionBends, force: true);
        }
        catch (Exception ex)
        {
            _suggestionNotice = $"Could not switch the second run: {ex.Message} The draft is unchanged.";
            _dirty = true;
        }
    }

    // Panel: first run End <-> Middle. This changes the connection itself, so the source, the
    // options and the draft are rebuilt from the same pick — never from a second prompt.
    private void SwitchStartMode(bool isEnd)
    {
        if (isEnd == _suggestionStartIsEnd) return;
        var terminals = isEnd ? _suggestionStartEnds : _suggestionStartMiddles;
        var source = isEnd ? _suggestionStartEndSource : _suggestionStartMiddleSource;
        if (terminals.Count == 0 || source is null)
        {
            _suggestionNotice = $"The first run cannot be connected at its {(isEnd ? "end" : "middle")}. The draft is unchanged.";
            _dirty = true;
            return;
        }
        try
        {
            _source = source!;
            _options = new RouteOptions(source.IsPipe, source.TypeId, source.SystemTypeId, source.LevelId, source.ElevationMm,
                source.DiameterMm, source.WidthMm, source.HeightMm, null, IsConduit: source.IsConduit);
            ResetDraft();
            _destination = null;
            _lastCandidate = null; _lastCandidateValid = false; _lastCandidateSeverity = RoutePreviewSeverity.Ok;
            RefreshTypeFeasibility();
            _suggestionStartIsEnd = isEnd;
            _suggestionNotice = "";
            ReplanSuggestions(_suggestionFittings, _suggestionBends, force: true);
        }
        catch (Exception ex)
        {
            _suggestionNotice = $"Could not switch the first run to its {(isEnd ? "end" : "middle")}: {ex.Message} The draft is unchanged.";
            _dirty = true;
        }
    }

    // Back to a draft that holds only the connection itself (source end or branch point), so no
    // route survives a settings change that could not be satisfied.
    private void ResetDraft()
    {
        if (_source is not { } source) return;
        _legSizes.Clear();
        _draft = new ViewportRouteDraft(Mm(source.Origin),
            source.DraftOutward is { } outward ? Direction(outward) : null, _draftMinimumMm,
            awaitingAnchor: false, branchAxis: source.PerpendicularAxis is { } axis ? Direction(axis) : null,
            allow45Branch: source.Allows45Branch);
    }

    // Keep inherited snapshots and precomputed proposals intact. A locked finish
    // can be removed with Backspace without discarding the rest of the draft.
    private string? SizeLockReason => _options.IsConduit ? "Conduit sizing is not editable here."
        : _reroute is not null ? "Reroute keeps the original run size."
        : _suggestionTargetId is not null ? "Suggestions use the source size for fitting and clearance checks."
        : _source is not (null or ExistingPipeConnection or MidPipeConnection or FamilyConnectorSource or PipeTapConnection) && _source is not DuctConnection { IsBranch: false } ? "Size changes for this source are not yet supported."
        : _destination is not null ? "Finish locked. Undo the finish (Backspace) to edit size."
        : null;

    private void ShowSize(bool applied = false)
    {
        if (_options.IsConduit) return;
        var hint = _source is PipeTapConnection tap
            ? _legSizes.Count == 0
                ? FormattableString.Invariant($"Tap branch (first leg) · maximum Ø{tap.MainDiameterMm:0.###} mm (main).")
                : FormattableString.Invariant($"Next leg · maximum Ø{tap.MainDiameterMm:0.###} mm (main). The tap's first leg keeps its size.")
            : _legSizes.Count == 0 && StartSizing is { } start
                ? $"First leg · source {RouteSizeInput.From(start.Original).Display} mm. " +
                    (CanResizeAtTurn ? "Another size adds a reducer at the start; the existing pipe keeps its size."
                    : start.RequiresTransition ? "Start straight for the reducer/transition." : "Changing size requires a straight start.")
                : "Applies to the next leg only. Earlier legs retain their sizes; change size on a straight run.";
        _overlay.ShowSize(CurrentSize, SizeLockReason, hint, applied);
    }

    private void ApplySize(RouteSizeInput input)
    {
        if (SizeLockReason is { } reason) throw new ArgumentException(reason);
        var size = input.Read(CurrentSize);
        if (!SizeTransition.Same(CurrentSize, size))
        {
            if (_legSizes.Count == 0 && StartSizing is { } sizing)
            {
                var straight = _source is not IExtendableRun end || !_draft.CanCommit || end.ContinuesStraight(Feet(_draft.Points[1]));
                sizing.SetRouteSize(size, straight);
                size = sizing.Route;
            }
            else if (_source is PipeTapConnection tap)
            {
                // The picked main has already passed Validate. Capture the proposed
                // branch size too, so its physical post-conditions use the new value.
                // After the first leg the snapshot keeps the branch diameter the takeoff
                // was validated against; later legs may still change size, but only
                // within the main, exactly like the first leg.
                if (_legSizes.Count == 0)
                    _source = PipeTapConnection.Capture(_document, tap.SourceId, tap.Origin, size.DiameterMm);
                else
                    PipeTapGeometry.ValidateBranchSize(tap.MainDiameterMm, size.DiameterMm);
            }
            _options = _options.WithSize(size);
            ClearNearby(); // Guides and captured finish plans depend on the route size.
            _commitFeedback.Clear();
            _message = $"Next leg size set to {RouteSizeInput.From(size).Display} mm. No model changes until Create.";
        }
        ShowSize(applied: true);
    }

    private void PointerChanged(ScreenPosition? pointer) { _pointer = pointer; _dirty = true; }
    private void Enqueue(ViewportRequest request)
    {
        if (_stopped) return;
        if (request.Operation == ViewportOperation.Cancel) _requests.Clear();
        if (_requests.Count >= 256) return;
        _requests.Enqueue(request); _dirty = true;
    }
    private void Tick(object? sender, EventArgs e)
    {
        if (_stopped) return;
        _overlay.PollNavigation();
        if (!_dirty && _requests.Count == 0 && Environment.TickCount64 - _lastCheck < 300) return;
        try { if (!_event.IsPending) _event.Raise(); }
        catch (ObjectDisposedException) { _timer.Stop(); }
    }

    public void Execute(UIApplication application)
    {
        if (_stopped || _executing) return;
        _executing = true;
        try
        {
            _lastCheck = Environment.TickCount64;
            // Cancellation must still work when the view is minimized/has no drawable rectangle.
            if (_requests.Any(request => request.Operation == ViewportOperation.Cancel)) { StopInApi(); return; }
            var uiDocument = application.ActiveUIDocument;
            if (!_document.IsValidObject || uiDocument is null || !uiDocument.Document.Equals(_document) ||
                uiDocument.ActiveView.Id != _viewId || uiDocument.ActiveView is not View3D { IsPerspective: false } view)
            { StopInApi(); return; }
            if (_document.IsReadOnly || _document.IsModifiable)
                throw new InvalidOperationException("The project is read-only or another model edit is active. The 3D draft was cancelled.");
            _source?.Validate(_document); // Navigation must never allow attachment to a changed/occupied source.
            var uiView = uiDocument.GetOpenUIViews().FirstOrDefault(v => v.ViewId == _viewId)
                ?? throw new InvalidOperationException("The source 3D view is no longer open.");
            var rectangle = uiView.GetWindowRectangle();
            var bounds = new ScreenBounds(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
            if (bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top) { EnterNavigation(true); return; }
            var corners = uiView.GetZoomCorners();
            bool Project(ScreenPosition screen, out RoutePoint candidate, out string reason)
            {
                if (!ViewportGeometry.TryProject(screen, bounds, Mm(corners[0]), Mm(corners[1]), Direction(view.RightDirection),
                    Direction(view.UpDirection), Direction(view.ViewDirection), _draft.Anchor, _draft.Plane, out var hit, out reason))
                { candidate = _draft.Anchor; return false; }
                candidate = _draft.AwaitingAnchor ? hit : ApplyElevationAndSlope(_draft.Constrain(hit));
                return true;
            }
            var redraw = _dirty; _dirty = false;
            if (!_navigating && SyncPlaneToView(view)) redraw = true;
            while (_requests.Count > 0)
            {
                var request = _requests.Dequeue();
                if (request.Operation == ViewportOperation.Cancel) { StopInApi(); return; }
                if (request.Operation is ViewportOperation.HoldNavigation or ViewportOperation.Suspend)
                { EnterNavigation(request.Operation == ViewportOperation.Suspend); continue; }
                if (request.Operation is ViewportOperation.Resume or ViewportOperation.ResumeAfterHold)
                {
                    // Re-check after the external-event wait: foreground/input may have changed.
                    if (request.Operation == ViewportOperation.ResumeAfterHold && !_overlay.CanResumeNavigation)
                    { EnterNavigation(true); continue; }
                    _overlay.StopNavigation();
                    _navigating = false; _recoveryWindow.Hide(); _pointer = null; redraw = true;
                    SyncPlaneToView(view);
                    _overlay.ShowDrawing(bounds); continue;
                }
                if (_navigating) continue;
                if (_draft.AwaitingAnchor && request.Operation is (ViewportOperation.Cycle or ViewportOperation.CycleDiagonal or
                    ViewportOperation.SelectPlane or ViewportOperation.Toggle45 or ViewportOperation.Letter))
                {
                    _draft.Compass.CancelPrefix();
                    _message = $"Choose the start point on the active {ViewportPlanes.ShortName(_draft.Plane)} plane first (or hold Space to switch ViewCube faces). Then you can change planes.";
                    continue;
                }
                if (request.Operation is not (ViewportOperation.Cycle or ViewportOperation.Letter)) _draft.Compass.CancelPrefix();
                if (request.Operation is ViewportOperation.Cycle or ViewportOperation.CycleDiagonal or ViewportOperation.Letter or
                    ViewportOperation.SelectPlane or ViewportOperation.Toggle45 or ViewportOperation.ToggleOrtho or ViewportOperation.Snap or ViewportOperation.Undo or
                    ViewportOperation.Pick or ViewportOperation.Create) ClearNearby();
                switch (request.Operation)
                {
                    case ViewportOperation.ClearPrefix: break;
                    case ViewportOperation.LabelsVisible:
                        RouteAnnotationDisplay.SetVisible(request.Value > 0, application); redraw = true; break;
                    case ViewportOperation.LabelTextColor:
                        RouteAnnotationDisplay.SetTextColor(request.TextColor, application); redraw = true; break;
                    case ViewportOperation.LiveDimensions:
                        _liveDimensions = request.Value > 0; redraw = true; break;
                    case ViewportOperation.KeepDimensions:
                        _keepDimensions = request.Value > 0; redraw = true; break;
                    case ViewportOperation.NearbyEnabled:
                        _nearbyEnabled = request.Value > 0; ClearNearby(); redraw = true; break;
                    case ViewportOperation.NearbyTakeoff:
                        _nearbyTakeoff = request.Value > 0 && !_options.IsPipe && !_options.IsConduit;
                        ClearNearby(); redraw = true; break;
                    case ViewportOperation.NextNearby:
                        if (_nearbyChoices.Count > 1)
                        {
                            _nearbyIndex = (_nearbyIndex + 1) % _nearbyChoices.Count;
                            _nearbyPinnedKey = Highlighted?.Key; _nearbyPinnedAt = _nearbySearchPointer; redraw = true;
                        }
                        break;
                    case ViewportOperation.UseNearby when !_draft.AwaitingAnchor && _destination is null:
                        _requests.Clear();
                        try
                        {
                            var shown = Highlighted;
                            if (shown?.Destination is not { } snapshot || !shown.CanUse)
                                throw new ArgumentException("No usable nearby target is highlighted. Hover near a target or use the native finish picker.");
                            // Validate the DISPLAYED snapshot before reacquiring: a stale target must
                            // never jump to another endpoint/element just because the pointer moved.
                            snapshot.ValidateRouteOptions(_document, _options);
                            snapshot.Validate(_document, Feet(_draft.Anchor));
                            var destination = RouteDestination.Capture(uiDocument, _options, Feet(_draft.Anchor), shown.TargetId,
                                shown.Point, shown.Takeoff, _source?.SourceId, endpoint: shown.Endpoint);
                            if (destination.Point.DistanceTo(shown.Point) > 1e-6)
                                throw new ArgumentException("The highlighted snap point changed. Hover again before using it.");
                            var report = ValidateCandidate(Mm(destination.Point), destination);
                            _draft.Accept(Mm(destination.Point)); _legSizes.Add(CurrentSize); _destination = destination; _commitFeedback.Clear();
                            _message = (report.Severity == RoutePreviewSeverity.SoftWarning ? "WARNING · " + report.Message + "\n" : "") +
                                destination.Label + ". Finish locked in preview only. Create connects it; Backspace removes the finish.";
                        }
                        catch (Exception ex) { _message = "Nearby snap not accepted; draft unchanged. " + ex.Message; }
                        ClearNearby(); _pointer = null; redraw = true; break;
                    case ViewportOperation.Cycle:
                        _draft.CyclePlane(request.Reverse, request.TimeMs); redraw = true;
                        _message = "Plane changed through the last point. Tab then Q restores the prior plane and toggles in-plane 45°; Tab then N/S/E/W/U/D selects an axis lock."; break;
                    case ViewportOperation.CycleDiagonal:
                        _draft.CycleDiagonalPlane(request.Reverse); redraw = true;
                        _message = "45° plane selected. Tab returns to main planes; Space alone holds navigation."; break;
                    case ViewportOperation.Letter:
                        if (_draft.TryLetter(request.Letter, request.TimeMs, Direction(view.ViewDirection)))
                        {
                            redraw = true;
                            if (request.Letter is 'Q' or 'q') _message = _draft.Diagonal45 ? "45° diagonal lock ON in the same plane. Tab + Q toggles off." : "45° diagonal lock OFF; current plane unchanged.";
                        }
                        break;
                    case ViewportOperation.SelectPlane:
                        _draft.SelectPlane(request.Plane); redraw = true; break;
                    case ViewportOperation.Toggle45: _draft.Toggle45(); redraw = true; break;
                    case ViewportOperation.ToggleOrtho:
                        if (_draft.Diagonal45) _draft.Toggle45();
                        _draft.Ortho = !_draft.Ortho; redraw = true; break;
                    case ViewportOperation.Snap: _draft.SetSnap(request.Value); redraw = true; break;
                    case ViewportOperation.SetSize when request.Size is { } size && _overlay.IsCurrentSizeEdit(size):
                        try { ApplySize(size); }
                        catch (Exception ex) { _overlay.RejectSize(ex.Message); }
                        redraw = true; break;
                    case ViewportOperation.SetSlope:
                        try { _slopePercent = SlopeGeometry.NormalizePercent(request.Value); _message = $"Slope set to {SlopeGeometry.Describe(_slopePercent)}."; }
                        catch (Exception ex) { _message = ex.Message; }
                        redraw = true; break;
                    case ViewportOperation.ToggleSlope:
                        _slopeEnabled = request.Value > 0;
                        _message = _slopeEnabled ? $"Slope ON ({SlopeGeometry.Describe(_slopePercent)})." : "Slope OFF.";
                        redraw = true; break;
                    case ViewportOperation.ToggleElevationSnap:
                        _elevationSnapEnabled = request.Value > 0;
                        _message = _elevationSnapEnabled ? "Elevation snap ON (levels / draft points)." : "Elevation snap OFF.";
                        redraw = true; break;
                    case ViewportOperation.Undo:
                        if (_destination is not null) { _destination = null; _message = "Finish snap removed. Continue routing or pick another destination."; }
                        if (_legSizes.Count > 0) _legSizes.RemoveAt(_legSizes.Count - 1);
                        _draft.Undo(); _commitFeedback.Clear(); redraw = true;
                        if (_draft.AwaitingAnchor)
                        {
                            _draft.EnsureFacingPlane(Direction(view.ViewDirection), out _);
                            _message = $"Click a new START point on the {ViewportPlanes.ShortName(_draft.Plane)} plane.";
                        }
                        break;
                    case ViewportOperation.FinishFamily or ViewportOperation.FinishSnap or ViewportOperation.FinishTakeoff when !_draft.AwaitingAnchor && _destination is null:
                        _requests.Clear(); _pointer = null; ClearNearby();
                        _overlay.HideForApi();
                        _server.Update(Preview(null, false), Dimensions(null, false)); uiDocument.RefreshActiveView();
                        try
                        {
                            var destination = request.Operation == ViewportOperation.FinishFamily
                                ? RouteDestination.PickFamily(uiDocument, _options, Feet(_draft.Anchor), _source?.SourceId)
                                : RouteDestination.Pick(uiDocument, _options, Feet(_draft.Anchor), request.Operation == ViewportOperation.FinishTakeoff, _source?.SourceId);
                            var point = Mm(destination.Point);
                            var report = ValidateCandidate(point, destination);
                            _draft.Accept(point); _legSizes.Add(CurrentSize); _destination = destination; _commitFeedback.Clear();
                            var warnPrefix = report.Severity == RoutePreviewSeverity.SoftWarning
                                ? "WARNING · " + report.Message + "\n"
                                : destination.ContentMissing ? "WARNING · " : "";
                            _message = warnPrefix + destination.Label +
                                ". Preview only. Inspect the final segment, then Create. Backspace removes the finish.";
                        }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { _message = "Finish pick cancelled. Your existing draft is unchanged."; }
                        catch (System.OperationCanceledException) { _message = "Finish pick cancelled. Your existing draft is unchanged."; }
                        catch (Exception ex) { _message = "Finish not snapped; draft unchanged. " + ex.Message; }
                        _requests.Clear(); _overlay.ShowDrawing(bounds); redraw = true; break;
                    case ViewportOperation.NextSuggestion when _suggestions.Count > 0:
                        AdoptSuggestion(_suggestionIndex + 1); redraw = true; break;
                    case ViewportOperation.PreviousSuggestion when _suggestions.Count > 0:
                        AdoptSuggestion(_suggestionIndex <= 1 ? _suggestions.Count : _suggestionIndex - 1); redraw = true; break;
                    case ViewportOperation.SetFittings when _suggestionStartEnds.Count + _suggestionStartMiddles.Count > 0:
                        ReplanSuggestions(request.Value < 0 ? null : (int)Math.Round(request.Value), _suggestionBends);
                        redraw = true; break;
                    case ViewportOperation.SetBends when _suggestionStartEnds.Count + _suggestionStartMiddles.Count > 0:
                        ReplanSuggestions(_suggestionFittings, (SuggestionBends)Math.Clamp((int)Math.Round(request.Value), 0, 2));
                        redraw = true; break;
                    case ViewportOperation.SetStartMode:
                        SwitchStartMode(request.Value > 0); redraw = true; break;
                    case ViewportOperation.SetEndMode:
                        SwitchEndMode(request.Value > 0); redraw = true; break;
                    case ViewportOperation.Pick when request.Screen is { } screen:
                        if (_destination is not null) { _message = "Finish is locked. Create to connect, or Backspace to remove the finish and keep drawing."; break; }
                        if (!Project(screen, out var pick, out var pickError)) _message = pickError;
                        else
                        {
                            try
                            {
                                var report = ValidateCandidate(pick);
                                var hadAnchor = !_draft.AwaitingAnchor;
                                _draft.Accept(pick); if (hadAnchor) _legSizes.Add(CurrentSize); _commitFeedback.Clear();
                                _message = report.Severity == RoutePreviewSeverity.SoftWarning
                                    ? "Point accepted with warning: " + report.Message + " Backspace undoes if needed."
                                    : "Point accepted. Tab changes the plane here; hold Space to navigate. Create commits the clicked route.";
                            }
                            catch (ArgumentException ex) { _message = ex.Message; }
                        }
                        redraw = true; break;
                    case ViewportOperation.Create:
                        // Enter and the button share this path. Never silently consume a Create.
                        // Discard duplicates; no successful route gets a second confirmation dialog.
                        _requests.Clear(); _pointer = null; _commitFeedback.Clear();
                        _overlay.HideForApi();
                        var committed = false;
                        try
                        {
                            if (!_draft.CanCommit)
                                throw new ArgumentException("Click to accept at least one route segment first. The gold cursor leg is not an accepted segment.");
                            var commitPoints = _draft.Points.Select(Feet).ToList();
                            if (_reroute is not null)
                            {
                                if (commitPoints.Count < 2) throw new ArgumentException("A reroute needs at least two points.");
                                commitPoints[0] = _reroute.StartPoint;
                                commitPoints[^1] = _reroute.EndPoint;
                            }
                            // Changing size after the first leg and then undoing back to zero
                            // legs leaves the snapshot on the old branch diameter. Re-capture
                            // it from the first leg that will actually be built, so the takeoff
                            // is verified against the size Create is about to use.
                            if (_legSizes.Count > 0 && _source is PipeTapConnection tap &&
                                Math.Abs(tap.DiameterMm - _legSizes[0].DiameterMm) > 0.001)
                                _source = PipeTapConnection.Capture(_document, tap.SourceId, tap.Origin, _legSizes[0].DiameterMm);
                            committed = RouteBuilder.Commit(application, _document, _options, _source, commitPoints,
                                requireConfirmation: false, showSuccessDialog: false, destination: _destination, keepAnnotations: _keepDimensions, reroute: _reroute, legSizes: _legSizes);
                            if (!committed) throw new InvalidOperationException("Revit did not complete the Create action.");
                        }
                        catch (Exception ex)
                        {
                            // RouteBuilder's transaction is already disposed/rolled back here.
                            // Cursor validation must not replace this diagnostic on the next tick.
                            ReportCreateFailure(ex);
                        }
                        if (committed)
                        {
                            StopInApi(); return; // cleanup errors are not misreported as transaction failures
                        }
                        _requests.Clear(); // ignore any keystrokes generated while the error dialog was open
                        _overlay.ShowDrawing(bounds); redraw = true; break;
                }
            }
            if (_stopped || _navigating) return;
            if (!_overlay.IsVisible) _overlay.ShowDrawing(bounds);
            else _overlay.Place(bounds);
            RoutePoint? cursor = null;
            var valid = false; var cursorMessage = "";
            var candidateReport = RouteFeasibilityResult.Ok;
            var cursorSeverity = RoutePreviewSeverity.Ok;
            if (_destination is null && _pointer is { } pointer)
            {
                if (Project(pointer, out var projected, out var reason))
                {
                    cursor = projected;
                    try
                    {
                        candidateReport = ValidateCandidate(projected);
                        valid = true;
                        cursorSeverity = candidateReport.Severity;
                        if (cursorSeverity == RoutePreviewSeverity.SoftWarning)
                            cursorMessage = "WARNING (clickable) · " + candidateReport.Message;
                    }
                    catch (ArgumentException ex)
                    {
                        cursorSeverity = RoutePreviewSeverity.HardBlock;
                        cursorMessage = ex.Message;
                    }
                }
                else
                {
                    cursorSeverity = RoutePreviewSeverity.HardBlock;
                    cursorMessage = reason;
                }
            }
            if (!_nearbyEnabled || _draft.AwaitingAnchor || _destination is not null) ClearNearby();
            else if (_pointer is { } nearPointer)
            {
                if (cursor is not { } nearCursor) ClearNearby();
                else if (Environment.TickCount64 >= _nearbySearchAfter)
                {
                    _nearbySearchAfter = Environment.TickCount64 + 180;
                    if (_nearbyPinnedAt is { } pinned && NearbySnapGeometry.PixelDistance(pinned, nearPointer) > 12)
                    { _nearbyPinnedKey = null; _nearbyPinnedAt = null; }
                    try
                    {
                        var found = NearbySnapSearch.Find(uiDocument, _options, Feet(_draft.Anchor), nearCursor, nearPointer,
                            bounds, corners[0], corners[1], NearbyReachMm, _nearbyTakeoff, _source?.SourceId,
                            (pt, dest) => ValidateCandidate(pt, dest));
                        _nearbyChoices = found.Choices; _nearbyLimited = found.Limited; _nearbyError = "";
                        var index = _nearbyPinnedKey is null ? -1 : _nearbyChoices.ToList().FindIndex(c => c.Key == _nearbyPinnedKey);
                        _nearbyIndex = Math.Max(0, index); _nearbyCursor = nearCursor; _nearbySearchPointer = nearPointer;
                    }
                    catch (Exception ex) { ClearNearby(); _nearbySearchAfter = Environment.TickCount64 + 500; _nearbyError = "Nearby search unavailable. Use the native finish picker. " + ex.Message; }
                    redraw = true;
                }
            }
            UpdateNearbyHud(bounds, corners, view);
            var draftReport = !_draft.AwaitingAnchor && _draft.Points.Count >= 2
                ? RouteFeasibility.Evaluate(_draft.Points, _legSizes, BuildFeasibilityContext(_destination))
                : RouteFeasibilityResult.Ok;
            if (cursor != _lastCandidate || valid != _lastCandidateValid || cursorSeverity != _lastCandidateSeverity) redraw = true;
            _lastCandidate = cursor; _lastCandidateValid = valid; _lastCandidateSeverity = cursorSeverity;
            var hudSeverity = _commitFeedback.Error is not null || cursorSeverity == RoutePreviewSeverity.HardBlock || draftReport.Severity == RoutePreviewSeverity.HardBlock
                ? RoutePreviewSeverity.HardBlock
                : cursorSeverity == RoutePreviewSeverity.SoftWarning || draftReport.Severity == RoutePreviewSeverity.SoftWarning
                    ? RoutePreviewSeverity.SoftWarning
                    : RoutePreviewSeverity.Ok;
            var statusMessage = string.IsNullOrEmpty(cursorMessage) && draftReport.Severity != RoutePreviewSeverity.Ok
                ? "WARNING · " + draftReport.Message
                : _message;
            var direction = _draft.Compass.Direction is { } locked ? CompassRouting.Label(locked) : _draft.Diagonal45 ? "45° IN-PLANE LOCK · Tab + Q" : $"Free · Ortho {(_draft.Ortho ? "on" : "off")}";
            ShowSize();
            _overlay.UpdateHud(_draft.AwaitingAnchor ? $"PLACE START POINT · {ViewportPlanes.ShortName(_draft.Plane)} plane" : $"{ViewportPlanes.Label(_draft.Plane)} · {direction}",
                _commitFeedback.Status(statusMessage, cursorMessage),
                (_source is not null ? _source.Label : "Standalone route · no existing connection") +
                (_destination is not null ? "\n" + _destination.Label : "") +
                (_options.IsConduit ? FormattableString.Invariant($" · Conduit Ø{_options.DiameterMm:0.##} mm") : _options.IsPipe ? FormattableString.Invariant($" · DN{_options.DiameterMm:0.##}") : $" · Duct {SizeTransition.Describe(CurrentSize)} mm (round guide)") +
                FormattableString.Invariant($"\n{_draft.ClickedCount} accepted points · Snap {_draft.SnapMm:0} mm\n{(_draft.AwaitingAnchor ? "Start plane" : "Last")} XYZ {_draft.Anchor.X:0.##}, {_draft.Anchor.Y:0.##}, {_draft.Anchor.Z:0.##} mm") +
                (cursor is { } p ? FormattableString.Invariant($"\nCursor {p.X:0.##}, {p.Y:0.##}, {p.Z:0.##} mm") : ""), _draft.Plane, _draft.ClickedCount, _destination is not null,
                _commitFeedback.Error ?? (_suggestionNotice.Length > 0 ? _suggestionNotice : null), hudSeverity);
            if (redraw)
            {
                _server.Update(Preview(cursor, valid, candidateReport, draftReport), Dimensions(cursor, valid));
                uiDocument.RefreshActiveView();
            }
            if (_server.RenderError is { } renderError)
                throw new InvalidOperationException("3D preview rendering failed: " + renderError + ". Use the original routing-pad command as a fallback.");
        }
        catch (Exception ex)
        {
            StopInApi();
            TaskDialog.Show("SmoothRoute 3D preview", ex.Message + "\n\nThe preview has been removed. No uncommitted draft elements are saved in the project.");
        }
        finally { _executing = false; }
    }

    private void ReportCreateFailure(Exception exception)
    {
        var context = "SmoothRoute 3D Routing — rejected Create\n" +
            (_source?.Label ?? "Standalone route") + "\n" + (_destination?.Label ?? "No destination snap") +
            FormattableString.Invariant($"\nCategory: {_options.CategoryName}; type: {_options.TypeId}; level: {_options.LevelId}; system: {_options.SystemTypeId}\n") +
            (_usesWidthAndHeight
                ? FormattableString.Invariant($"W/H: {_options.WidthMm:0.###}/{_options.HeightMm:0.###} mm; ")
                : FormattableString.Invariant($"Diameter: {_options.DiameterMm:0.###} mm; ")) +
            FormattableString.Invariant($"keep labels: {_keepDimensions}\nAccepted points: {_draft.ClickedCount}") +
            "\n" + string.Join("\n", _draft.Points.Select((p, i) => FormattableString.Invariant($"{i}: {p.X:0.###}, {p.Y:0.###}, {p.Z:0.###} mm")));
        _commitFeedback.Reject(exception, context);
        _message = _commitFeedback.Error!;
        Trace.TraceError(_commitFeedback.Details);
        new TaskDialog("SmoothRoute — route not created")
        {
            MainInstruction = "Create did not complete — draft retained",
            MainContent = exception.Message + "\n\nThe route is still a draft (with the failing corner/legs highlighted in red in 3D), not a completed connection. " +
                "Expand the details below for the exact error and route context. " +
                "After closing this message you can edit/retry, Backspace to undo a point, or Esc to cancel. " +
                "For a fitting failure, check the loaded junction family, size range and space for the fitting; do not switch Tee/Tap blindly.",
            ExpandedContent = _commitFeedback.Details,
            CommonButtons = TaskDialogCommonButtons.Close
        }.Show();
    }

    private double NearbyReachMm => Math.Max(500, 2 * _draft.SnapMm);
    private void ClearNearby()
    {
        _nearbyChoices = Array.Empty<NearbySnapChoice>(); _nearbyIndex = 0; _nearbyLimited = false;
        _nearbyPinnedKey = null; _nearbyPinnedAt = null; _nearbyCursor = null; _nearbySearchPointer = null;
        _nearbySearchAfter = 0; _nearbyError = "";
    }
    private void UpdateNearbyHud(ScreenBounds bounds, IList<XYZ> corners, View3D view)
    {
        var shown = Highlighted;
        ScreenPosition? from = null, target = null;
        if (shown is not null && _nearbyCursor is not null &&
            NearbySnapGeometry.TryToScreen(Mm(shown.Point), bounds, Mm(corners[0]), Mm(corners[1]), Direction(view.RightDirection), Direction(view.UpDirection), out var b) && bounds.Contains(b) &&
            NearbySnapGeometry.TryToScreen(_draft.Anchor, bounds, Mm(corners[0]), Mm(corners[1]), Direction(view.RightDirection), Direction(view.UpDirection), out var a))
        { from = a; target = b; }
        else if (shown is not null) { ClearNearby(); shown = null; }
        var idle = !_nearbyEnabled ? "Nearby guides off. Native finish picking is still available."
            : _draft.AwaitingAnchor ? "Choose your route start first; then nearby connection guides become available."
            : _destination is not null ? "Finish locked. Create to connect, or Backspace to continue drawing."
            : $"Hover near a {_options.CategoryName} endpoint or perpendicular branch point. Guide reach {NearbyReachMm:0} mm from the grid/Ortho cursor. Ordinary clicks do NOT connect.";
        var status = shown is null ? (string.IsNullOrEmpty(_nearbyError) ? idle : _nearbyError)
            : $"{(_pointer is null ? "Last nearby" : "Nearby")} {_nearbyIndex + 1}/{_nearbyChoices.Count}: {shown.Name}\n3D cursor gap {shown.GapMm:0.#} mm · final leg {Feet(_draft.Anchor).DistanceTo(shown.Point) * 304.8:0.#} mm\n" +
                (shown.CanUse ? shown.Destination!.Label + "\nGuide only — use highlighted snap, then Create." : "BLOCKED: " + shown.Error);
        if (_nearbyLimited) status += "\nSearch capped in this dense area; use Next target or the native finish picker for other objects.";
        _overlay.UpdateNearby(status, shown?.CanUse == true, _nearbyChoices.Count > 1, from, target);
    }

    private void RefreshTypeFeasibility()
    {
        // The native profile decides which dimensions matter. New Route supplies
        // defaults for all three fields, even ones this profile doesn't use.
        var shape = !_options.IsPipe && !_options.IsConduit && _document.GetElement(_options.TypeId) is Autodesk.Revit.DB.Mechanical.DuctType ductType
            ? ductType.Shape : ConnectorProfileType.Round;
        if (!_options.IsPipe && !_options.IsConduit && _source is not null && _document.GetElement(_source.SourceId) is MEPCurve curve)
            shape = curve.ConnectorManager.Connectors.Cast<Connector>().First(c => c.ConnectorType == ConnectorType.End).Shape;
        _usesWidthAndHeight = shape is ConnectorProfileType.Rectangular or ConnectorProfileType.Oval;
        try
        {
            if (_options.IsConduit)
            {
                var cap = SuggestionContent.ReadConduitCapabilities(_document, _options.TypeId);
                _typeHasElbow = cap?.HasBend ?? true;
                _typeHasUnion = cap?.HasUnion ?? true;
                _typeHasJunction = cap?.HasTee ?? true;
                return;
            }
            var elbows = FittingContentReader.Read(_document, _options.TypeId, RoutingPreferenceRuleGroupType.Elbows);
            var unions = FittingContentReader.Read(_document, _options.TypeId, RoutingPreferenceRuleGroupType.Unions);
            var junctions = FittingContentReader.Read(_document, _options.TypeId, RoutingPreferenceRuleGroupType.Junctions);
            _typeHasElbow = !elbows.Known || elbows.HasRules;
            _typeHasUnion = !unions.Known || unions.HasRules;
            _typeHasJunction = (!junctions.Known || junctions.HasRules) &&
                (_source is null || _source.PerpendicularAxis is null || !_options.IsPipe ||
                 SuggestionContent.DescribeTapStart(_document, _source.SourceId).Length == 0);
        }
        catch (Exception)
        {
            _typeHasElbow = _typeHasUnion = _typeHasJunction = true;
        }
    }

    private RouteFeasibilityContext BuildFeasibilityContext(RouteDestination? destination)
    {
        var startKind = _source switch
        {
            null => RouteStartKind.Standalone,
            FamilyConnectorSource => RouteStartKind.FamilyConnector,
            { PerpendicularAxis: not null } => RouteStartKind.BranchTeeOrTap,
            _ => RouteStartKind.ExtendableOpenEnd
        };
        var startOutward = _source?.DraftOutward is { } sOut ? Direction(sOut) : (RoutePoint?)null;
        var startFrame = _source switch
        {
            DuctConnection dc => dc.TerminalFrame,
            FamilyConnectorSource { Shape: ConnectorProfileType.Rectangular } fc =>
                new DuctTerminalFrame(true, false, fc.WidthMm, fc.HeightMm, Direction(fc.Outward), Direction(fc.RouteWidthAxis)),
            _ => (DuctTerminalFrame?)null
        };
        var endKind = destination switch
        {
            null => RouteEndKind.None,
            { IsFamilyConnector: true } => RouteEndKind.FamilyConnector,
            { Kind: DestinationKind.OpenEnd } => RouteEndKind.OpenEnd,
            _ => RouteEndKind.BranchTeeOrTap
        };
        return new RouteFeasibilityContext(
            CategoryName: _options.CategoryName,
            IsPipe: _options.IsPipe,
            IsConduit: _options.IsConduit,
            IsRectangularDuct: _usesWidthAndHeight,
            DiameterMm: _options.DiameterMm,
            WidthMm: _options.WidthMm,
            HeightMm: _options.HeightMm,
            MinimumCurveMm: _draftMinimumMm,
            HasElbowRule: _typeHasElbow,
            HasUnionRule: _typeHasUnion,
            HasSourceJunctionRule: _typeHasJunction,
            StartKind: startKind,
            StartOutward: startOutward,
            StartDuctFrame: startFrame,
            EndKind: endKind,
            EndOutward: destination is { } d ? Direction(d.Outward) : null,
            EndHasElbowRule: destination?.HasElbowRule ?? true,
            EndHasUnionRule: destination?.HasUnionRule ?? true,
            EndHasJunctionRule: destination?.HasJunctionRule ?? true,
            EndDuctFrame: destination?.TerminalFrame,
            EndSizeTransitionMessage: destination?.SizeTransitionMessage,
            StartNeedsTransition: StartSizing?.RequiresTransition == true,
            StartReducerLegMm: CanResizeAtTurn && StartSizing is { } sizing ? SizedRouteGeometry.SeparateStartLegMm(sizing.Original, sizing.Route) : 0);
    }

    private RouteFeasibilityResult ValidateCandidate(RoutePoint candidate, RouteDestination? destination = null)
    {
        _draft.Validate(candidate);
        if (!_draft.AwaitingAnchor && _draft.Points.Count == 1)
        {
            if (StartSizing is { } start) start.SetRouteSize(CurrentSize, true);
            _source?.ValidateDirection(Feet(candidate));
        }
        if (!XYZ.IsWithinLengthLimits(Feet(candidate))) throw new ArgumentException("Point exceeds Revit's model coordinate limits.");
        if (_draft.AwaitingAnchor) return RouteFeasibilityResult.Ok;
        _ = SizedRouteGeometry.Normalize(_draft.Points.Append(candidate).ToArray(), _legSizes.Append(CurrentSize).ToArray(), _draftMinimumMm);
        var report = RouteFeasibility.Evaluate(_draft.Points.Append(candidate).ToArray(), _legSizes.Append(CurrentSize).ToArray(), BuildFeasibilityContext(destination));
        if (report.Severity == RoutePreviewSeverity.HardBlock)
            throw new ArgumentException(report.Message);
        return report;
    }

    private IReadOnlyList<AnnotationMeasure> Dimensions(RoutePoint? cursor, bool valid)
    {
        if (!RouteAnnotationDisplay.Visible || !_liveDimensions || _draft.AwaitingAnchor) return Array.Empty<AnnotationMeasure>();
        var result = new List<AnnotationMeasure>();
        var radius = CurrentSize.AnnotationRadiusMm;
        // Cursor first so the unaccepted leg remains visible within the label budget.
        if (_destination is null && Highlighted is null && valid && cursor is { } p && RouteGeometry.Distance(_draft.Anchor, p) > 0.1)
            result.Add(new(_draft.Anchor, p, radius, true));
        for (var i = 1; i < _draft.Points.Count; i++)
            result.Add(new(_draft.Points[i - 1], _draft.Points[i], _legSizes[i - 1].AnnotationRadiusMm));
        return result;
    }

    private IReadOnlyList<PreviewLine> Preview(RoutePoint? cursor, bool valid,
        RouteFeasibilityResult? candidateOverride = null, RouteFeasibilityResult? draftOverride = null)
    {
        var step = Math.Max(_draft.SnapMm, 500);
        if (!_draft.AwaitingAnchor)
        {
            var draftReport = draftOverride ?? (_draft.Points.Count >= 2
                ? RouteFeasibility.Evaluate(_draft.Points, _legSizes, BuildFeasibilityContext(_destination))
                : RouteFeasibilityResult.Ok);
            var candidateReport = candidateOverride ?? RouteFeasibilityResult.Ok;
            var candidateInk = !valid
                ? PreviewInk.Invalid
                : candidateReport.Severity == RoutePreviewSeverity.SoftWarning
                    ? PreviewInk.Warning
                    : PreviewInk.Candidate;

            HashSet<int>? warningSegs = null;
            if (draftReport.Severity == RoutePreviewSeverity.SoftWarning && draftReport.FlaggedSegments.Count > 0)
                warningSegs = new HashSet<int>(draftReport.FlaggedSegments);
            if (Highlighted is null && cursor is not null && valid &&
                candidateReport.Severity == RoutePreviewSeverity.SoftWarning)
            {
                foreach (var seg in candidateReport.FlaggedSegments)
                    if (seg < _draft.Points.Count - 1)
                        (warningSegs ??= new HashSet<int>()).Add(seg);
            }

            HashSet<int>? invalidSegs = null;
            if (draftReport.Severity == RoutePreviewSeverity.HardBlock && draftReport.FlaggedSegments.Count > 0)
                invalidSegs = new HashSet<int>(draftReport.FlaggedSegments);
            if (_commitFeedback.FailedPointMm is { } failedCorner)
            {
                foreach (var seg in RouteFeasibility.FindSegmentsTouchingPoint(_draft.Points, failedCorner))
                    (invalidSegs ??= new HashSet<int>()).Add(seg);
            }

            var diameter = CurrentSize.GuideDiameterMm;
            var lines = ViewportGeometry.BuildPreview(_draft.Points, Highlighted is null ? cursor : null, valid,
                _draft.Plane, diameter, step, candidateInk, warningSegs, invalidSegs,
                _commitFeedback.FailedPointMm, _legSizes.Select(s => s.GuideDiameterMm).ToArray()).ToList();
            if (_destination is { } target)
            {
                lines.Add(new PreviewLine(Mm(target.MainStart), Mm(target.MainEnd), PreviewInk.Candidate));
                var p = Mm(target.Point); var radius = Math.Max(100, diameter / 2);
                foreach (var axis in new[] { new RoutePoint(radius, 0, 0), new RoutePoint(0, radius, 0), new RoutePoint(0, 0, radius) })
                    lines.Add(new PreviewLine(ViewportGeometry.Subtract(p, axis), ViewportGeometry.Add(p, axis), PreviewInk.Candidate));
            }
            if (_destination is null && Highlighted is { } near)
            {
                var ink = near.CanUse ? PreviewInk.Nearby : PreviewInk.NearbyBlocked;
                var dash = Math.Max(30, _draft.SnapMm / 4);
                lines.AddRange(NearbySnapGeometry.Dashed(_draft.Anchor, Mm(near.Point), dash, ink));
                lines.AddRange(NearbySnapGeometry.Dashed(Mm(near.MainStart), Mm(near.MainEnd), dash, ink));
                if (cursor is { } raw)
                {
                    var r = Math.Max(20, _draft.SnapMm / 10);
                    lines.Add(new(raw with { X = raw.X - r }, raw with { X = raw.X + r }, PreviewInk.Candidate));
                    lines.Add(new(raw with { Y = raw.Y - r }, raw with { Y = raw.Y + r }, PreviewInk.Candidate));
                }
                var p = Mm(near.Point); var radius = Math.Max(60, diameter / 2);
                foreach (var axis in new[] { new RoutePoint(radius, 0, 0), new RoutePoint(0, radius, 0), new RoutePoint(0, 0, radius) })
                    lines.Add(new(ViewportGeometry.Subtract(p, axis), ViewportGeometry.Add(p, axis), ink));
            }
            return lines;
        }
        // Before the first click: grid + cursor cross + anchor cross only, never a segment from
        // the seed. The grid is drawn on the plane that is face-on to the camera, because the
        // working plane itself is edge-on on a flat ViewCube face and its grid would collapse to
        // a single line. The route keeps _draft.Plane; only the visual guide changes.
        var gridPlane = _lastViewDirection is { } facing
            ? ViewportPlanes.BestFacingPlane(facing, _draft.Plane)
            : _draft.Plane;
        return ViewportGeometry.BuildAnchorPreview(_draft.Anchor, cursor, valid, step, _draft.Plane, gridPlane);
    }

    private bool SyncPlaneToView(View3D view)
    {
        var viewDir = ViewportGeometry.Unit(Direction(view.ViewDirection));
        if (_lastViewDirection is { } prev && RouteGeometry.Distance(prev, viewDir) <= 1e-4)
            return false;
        var firstSync = !_hasSyncedView;
        _hasSyncedView = true;
        _lastViewDirection = viewDir;
        if (!_draft.EnsureFacingPlane(viewDir, out var switched))
            return false;
        ClearNearby();
        if (_draft.AwaitingAnchor)
            _message = $"Click the START point on the {ViewportPlanes.ShortName(switched)} plane. No connection or model elements are created yet.";
        else if (firstSync && _source is not null)
            _message += $" Working plane set to {ViewportPlanes.Label(switched)} for this view.";
        else
        {
            // Name the ViewCube face the user actually clicked, so "Front switched to XZ" is
            // explicit rather than leaving them to infer it from a view that is edge-on to
            // whatever plane was current before.
            var face = ViewportPlanes.FacingName(viewDir);
            _message = _draft.Points.Count >= 2
                ? $"ViewCube face {face}: working plane set to {ViewportPlanes.Label(switched)}. That leg was pulled onto the new plane so it stays visible; continue drawing, or press Tab to change planes."
                : $"ViewCube face {face}: working plane set to {ViewportPlanes.Label(switched)}. Press Tab to change planes.";
        }
        return true;
    }

    private RoutePoint ApplyElevationAndSlope(RoutePoint candidate)
    {
        if (_draft.AwaitingAnchor) return candidate;
        if (_slopeEnabled)
            return SlopeGeometry.ApplySlope(_draft.Anchor, candidate, _slopePercent);
        if (!_elevationSnapEnabled) return candidate;

        var targets = new List<ElevationTarget>(16);
        foreach (var p in _draft.Points)
            targets.Add(new ElevationTarget("Draft point Z", p.Z));
        if (_document.IsValidObject)
        {
            try
            {
                foreach (var level in new FilteredElementCollector(_document).OfClass(typeof(Level)).Cast<Level>())
                {
                    var z = level.ProjectElevation * 304.8;
                    if (double.IsFinite(z))
                        targets.Add(new ElevationTarget($"Level: {level.Name}", z));
                }
            }
            catch { /* elevation snap is advisory; ignore level query failures */ }
        }
        var tol = Math.Clamp(_draft.SnapMm * 0.5, 25, 300);
        return ElevationSnap.Apply(candidate, targets, tol, out _);
    }

    private void EnterNavigation(bool recovery)
    {
        if (recovery) _overlay.StopNavigation();
        ClearNearby();
        _lastViewDirection = null;
        _navigating = true; _pointer = null; _lastCandidate = null; _lastCandidateValid = false; _lastCandidateSeverity = RoutePreviewSeverity.Ok;
        _draft.Compass.CancelPrefix(); _overlay.HideForApi();
        _server.Update(Preview(null, false), Dimensions(null, false));
        _application.ActiveUIDocument?.RefreshActiveView();
        if (recovery && !_recoveryWindow.IsVisible)
        {
            _recoveryWindow.Left = _overlay.Left + Math.Max(0, _overlay.Width - _recoveryWindow.Width - 12);
            _recoveryWindow.Top = _overlay.Top + 12;
            _recoveryWindow.Show();
        }
    }
    private void ViewActivated(object? sender, ViewActivatedEventArgs e)
    {
        if (!_stopped && (!e.CurrentActiveView.Document.Equals(_document) || e.CurrentActiveView.Id != _viewId)) StopInApi(false);
    }
    private void DocumentClosing(object? sender, DocumentClosingEventArgs e)
    {
        if (!_stopped && e.Document.Equals(_document)) StopInApi(false);
    }
    public void StopInApi(bool refresh = true)
    {
        if (_stopped) return;
        _stopped = true; if (ReferenceEquals(Current, this)) Current = null;
        _timer.Stop(); _timer.Tick -= Tick; _requests.Clear();
        _application.ViewActivated -= ViewActivated;
        _application.Application.DocumentClosing -= DocumentClosing;
        _overlay.PointerChanged -= PointerChanged;
        _overlay.StopNavigation();
        try { _server.Dispose(); } catch (Exception ex) { Trace.TraceError("SmoothRoute preview cleanup: " + ex); }
        _overlay.CloseFromApi(); _recoveryWindow.CloseFromApi();
        // ExternalEvent lifetime is independent of document transactions. Defer if inside its callback.
        if (_executing) _overlay.Dispatcher.BeginInvoke(new Action(() => _event.Dispose()));
        else _event.Dispose();
        if (refresh && _document.IsValidObject && _application.ActiveUIDocument is { } uiDocument && uiDocument.Document.Equals(_document))
        {
            try { uiDocument.RefreshActiveView(); } catch (Exception ex) { Trace.TraceError("SmoothRoute redraw cleanup: " + ex); }
        }
    }
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint Direction(XYZ p) => new(p.X, p.Y, p.Z);
    private static XYZ Feet(RoutePoint p) => new(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);
}
