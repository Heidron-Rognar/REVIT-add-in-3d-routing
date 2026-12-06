using System.Diagnostics;
using System.Windows.Interop;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace SmoothRoute;

internal sealed class ViewportRouteSession : IExternalEventHandler
{
    public static ViewportRouteSession? Current { get; private set; }
    private readonly UIApplication _application;
    private readonly Document _document;
    private readonly ElementId _viewId;
    private readonly IRouteSource? _source;
    private readonly RouteOptions _options;
    private RouteDestination? _destination;
    private readonly ViewportRouteDraft _draft;
    private readonly RoutePreviewServer _server;
    private readonly ViewportRouteOverlay _overlay;
    private readonly ViewportRecoveryWindow _recoveryWindow;
    private readonly Queue<ViewportRequest> _requests = new();
    private readonly ExternalEvent _event;
    private readonly DispatcherTimer _timer;
    private ScreenPosition? _pointer;
    private RoutePoint? _lastCandidate;
    private bool _lastCandidateValid;
    private bool _dirty = true;
    private bool _navigating;
    private bool _stopped;
    private bool _executing;
    private long _lastCheck;
    private string _message = "Click the model area to place the first point. Create real pipes commits clicked points immediately; no extra confirmation.";

    private ViewportRouteSession(UIApplication application, RouteOptions options, XYZ start,
        IRouteSource? source = null)
    {
        _application = application; _document = application.ActiveUIDocument.Document;
        _viewId = _document.ActiveView.Id; _source = source;
        _options = options;
        var minimum = Math.Max(3, application.Application.ShortCurveTolerance * 304.8 * 1.01);
        _draft = new ViewportRouteDraft(Mm(start), source?.DraftOutward is { } outward ? Direction(outward) : null, minimum,
            awaitingAnchor: source is null, branchAxis: source?.PerpendicularAxis is { } axis ? Direction(axis) : null);
        if (source is null) _message = "Click the START point on the level + offset XY plane. No connection or model elements are created yet.";
        else if (source.PerpendicularAxis is not null) _message = source.CommitDescription + " First segment must be perpendicular (90°). No main edits occur during preview.";
        _server = new RoutePreviewServer(_document, _viewId);
        _overlay = new ViewportRouteOverlay(Enqueue, application.MainWindowHandle, source is not null, options.IsPipe, options.IsConduit); _overlay.PointerChanged += PointerChanged;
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
        // Seed only the visual grid at the screen centre on the chosen elevation. This is NOT
        // a clicked anchor, native work plane, model element, connection or route segment.
        if (!ViewportGeometry.TryProject(new ScreenPosition(1, 1), new ScreenBounds(0, 0, 2, 2),
            Mm(corners[0]), Mm(corners[1]), Direction(view.RightDirection), Direction(view.UpDirection),
            Direction(view.ViewDirection), new RoutePoint(0, 0, elevation), ViewportPlane.XY, out var seed, out _))
            throw new ArgumentException("The starting XY plane is edge-on or cannot be projected. Orbit Revit to an isometric/Top view, then start 3D Routing → New route again. No session was started.");
        StartSession(application, options, Feet(seed));
    }

    private static void StartSession(UIApplication application, RouteOptions options, XYZ start, IRouteSource? source = null)
    {
        if (Current is not null) throw new InvalidOperationException("A 3D routing session is already active.");
        if (!XYZ.IsWithinLengthLimits(start)) throw new ArgumentException("The route start is outside Revit's model coordinate limits.");
        var session = new ViewportRouteSession(application, options, start, source);
        Current = session;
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

    public void ResumeInApi(UIApplication application)
    {
        Enqueue(new ViewportRequest(ViewportOperation.Resume)); Execute(application);
    }
    public string GetName() => "SmoothRoute 3D viewport route preview and commit";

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
                candidate = _draft.AwaitingAnchor ? hit : _draft.Constrain(hit); return true;
            }
            var redraw = _dirty; _dirty = false;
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
                    _overlay.ShowDrawing(bounds); continue;
                }
                if (_navigating) continue;
                if (_draft.AwaitingAnchor && request.Operation is (ViewportOperation.Cycle or ViewportOperation.CycleDiagonal or
                    ViewportOperation.SelectPlane or ViewportOperation.Letter))
                {
                    _draft.Compass.CancelPrefix();
                    _message = "Choose the start point on the selected level + offset XY plane first. Then you can change planes.";
                    continue;
                }
                if (request.Operation is not (ViewportOperation.Cycle or ViewportOperation.Letter)) _draft.Compass.CancelPrefix();
                switch (request.Operation)
                {
                    case ViewportOperation.ClearPrefix: break;
                    case ViewportOperation.Cycle:
                        _draft.CyclePlane(request.Reverse, request.TimeMs); redraw = true;
                        _message = "Plane changed through the last point. Tab then N/S/E/W/U/D selects an internal-axis direction lock."; break;
                    case ViewportOperation.CycleDiagonal:
                        _draft.CycleDiagonalPlane(request.Reverse); redraw = true;
                        _message = "45° plane selected. Tab returns to main planes; Space alone holds navigation."; break;
                    case ViewportOperation.Letter:
                        if (_draft.TryLetter(request.Letter, request.TimeMs)) redraw = true;
                        break;
                    case ViewportOperation.SelectPlane:
                        _draft.SelectPlane(request.Plane); redraw = true; break;
                    case ViewportOperation.ToggleOrtho: _draft.Ortho = !_draft.Ortho; redraw = true; break;
                    case ViewportOperation.Snap: _draft.SetSnap(request.Value); redraw = true; break;
                    case ViewportOperation.Undo:
                        if (_destination is not null) { _destination = null; _message = "Finish snap removed. Continue routing or pick another destination."; }
                        _draft.Undo(); redraw = true;
                        if (_draft.AwaitingAnchor) _message = "Click a new START point on the level + offset XY plane.";
                        break;
                    case ViewportOperation.FinishSnap or ViewportOperation.FinishTakeoff when !_draft.AwaitingAnchor && _destination is null:
                        _requests.Clear(); _pointer = null;
                        _overlay.HideForApi();
                        try
                        {
                            var destination = RouteDestination.Pick(uiDocument, _options, Feet(_draft.Anchor),
                                request.Operation == ViewportOperation.FinishTakeoff, _source?.SourceId);
                            var point = Mm(destination.Point);
                            ValidateCandidate(point);
                            _draft.Accept(point); _destination = destination;
                            _message = destination.Label + ". Preview only. Inspect the final segment, then Create. Backspace removes the finish.";
                        }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { _message = "Finish pick cancelled. Your existing draft is unchanged."; }
                        catch (Exception ex) { _message = "Finish not snapped; draft unchanged. " + ex.Message; }
                        _requests.Clear(); _overlay.ShowDrawing(bounds); redraw = true; break;
                    case ViewportOperation.Pick when request.Screen is { } screen:
                        if (_destination is not null) { _message = "Finish is locked. Create to connect, or Backspace to remove the finish and keep drawing."; break; }
                        if (!Project(screen, out var pick, out var pickError)) _message = pickError;
                        else
                        {
                            try
                            {
                                ValidateCandidate(pick);
                                _draft.Accept(pick);
                                _message = "Point accepted. Tab changes the plane here; hold Space to navigate. Create commits the clicked route.";
                            }
                            catch (ArgumentException ex) { _message = ex.Message; }
                        }
                        redraw = true; break;
                    case ViewportOperation.Create when _draft.CanCommit:
                        // One explicit action commits only accepted points. Ignore queued duplicate Creates.
                        _requests.Clear();
                        _overlay.HideForApi();
                        try
                        {
                            if (RouteBuilder.Commit(application, _document, _options, _source, _draft.Points.Select(Feet).ToList(), requireConfirmation: false, showSuccessDialog: false, destination: _destination))
                            { StopInApi(); return; }
                            _message = "Creation was not completed. Your draft is still available.";
                        }
                        catch (Exception ex)
                        {
                            _message = "Creation failed; the route transaction was rolled back. Draft retained. " + ex.Message;
                        }
                        _overlay.ShowDrawing(bounds); redraw = true; break;
                }
            }
            if (_stopped || _navigating) return;
            if (!_overlay.IsVisible) _overlay.ShowDrawing(bounds);
            else _overlay.Place(bounds);
            RoutePoint? cursor = null;
            var valid = false; var cursorMessage = "";
            if (_destination is null && _pointer is { } pointer)
            {
                if (Project(pointer, out var projected, out var reason))
                {
                    cursor = projected;
                    try
                    {
                        ValidateCandidate(projected);
                        valid = true;
                    }
                    catch (ArgumentException ex) { cursorMessage = ex.Message; }
                }
                else cursorMessage = reason;
            }
            if (cursor != _lastCandidate || valid != _lastCandidateValid) redraw = true;
            _lastCandidate = cursor; _lastCandidateValid = valid;
            var direction = _draft.Compass.Direction is { } locked ? CompassRouting.Label(locked) : $"Free · Ortho {(_draft.Ortho ? "on" : "off")}";
            _overlay.UpdateHud(_draft.AwaitingAnchor ? "PLACE START POINT · XY plane" : $"{ViewportPlanes.Label(_draft.Plane)} · {direction}",
                string.IsNullOrEmpty(cursorMessage) ? _message : cursorMessage,
                (_source is not null ? _source.Label : "Standalone route · no existing connection") +
                (_destination is not null ? "\n" + _destination.Label : "") +
                (_options.IsConduit ? FormattableString.Invariant($" · Conduit Ø{_options.DiameterMm:0.##} mm") : _options.IsPipe ? FormattableString.Invariant($" · DN{_options.DiameterMm:0.##}") : " · Duct (nominal round guide)") +
                FormattableString.Invariant($"\n{_draft.ClickedCount} accepted points · Snap {_draft.SnapMm:0} mm\n{(_draft.AwaitingAnchor ? "Start plane" : "Last")} XYZ {_draft.Anchor.X:0.##}, {_draft.Anchor.Y:0.##}, {_draft.Anchor.Z:0.##} mm") +
                (cursor is { } p ? FormattableString.Invariant($"\nCursor {p.X:0.##}, {p.Y:0.##}, {p.Z:0.##} mm") : ""), _draft.Plane, _draft.ClickedCount, _destination is not null);
            if (redraw)
            {
                _server.Update(Preview(cursor, valid));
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

    private void ValidateCandidate(RoutePoint candidate)
    {
        _draft.Validate(candidate);
        if (!_draft.AwaitingAnchor && _draft.Points.Count == 1) _source?.ValidateDirection(Feet(candidate));
        if (!XYZ.IsWithinLengthLimits(Feet(candidate))) throw new ArgumentException("Point exceeds Revit's model coordinate limits.");
    }

    private IReadOnlyList<PreviewLine> Preview(RoutePoint? cursor, bool valid)
    {
        var step = Math.Max(_draft.SnapMm, 500);
        if (!_draft.AwaitingAnchor)
        {
            var lines = ViewportGeometry.BuildPreview(_draft.Points, cursor, valid, _draft.Plane, _options.DiameterMm, step).ToList();
            if (_destination is { } target)
            {
                lines.Add(new PreviewLine(Mm(target.MainStart), Mm(target.MainEnd), PreviewInk.Candidate));
                var p = Mm(target.Point); var radius = Math.Max(100, _options.DiameterMm / 2);
                foreach (var axis in new[] { new RoutePoint(radius, 0, 0), new RoutePoint(0, radius, 0), new RoutePoint(0, 0, radius) })
                    lines.Add(new PreviewLine(ViewportGeometry.Subtract(p, axis), ViewportGeometry.Add(p, axis), PreviewInk.Candidate));
            }
            return lines;
        }
        // Before the first click: grid + cursor cross only, never a segment from the seed.
        return ViewportGeometry.BuildAnchorPreview(_draft.Anchor, cursor, valid, step);
    }

    private void EnterNavigation(bool recovery)
    {
        if (recovery) _overlay.StopNavigation();
        _navigating = true; _pointer = null; _lastCandidate = null; _lastCandidateValid = false; _draft.Compass.CancelPrefix(); _overlay.HideForApi();
        _server.Update(Preview(null, false));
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
