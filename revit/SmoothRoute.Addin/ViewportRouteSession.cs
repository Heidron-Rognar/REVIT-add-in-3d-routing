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
    private readonly ExistingPipeConnection _source;
    private readonly RouteOptions _options;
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

    private ViewportRouteSession(UIApplication application, ExistingPipeConnection source)
    {
        _application = application; _document = application.ActiveUIDocument.Document;
        _viewId = _document.ActiveView.Id; _source = source;
        _options = new RouteOptions(true, source.TypeId, source.SystemTypeId, source.LevelId, source.ElevationMm,
            source.DiameterMm, 400, 200, null);
        var minimum = Math.Max(3, application.Application.ShortCurveTolerance * 304.8 * 1.01);
        _draft = new ViewportRouteDraft(Mm(source.Origin), Direction(source.OutwardDirection), minimum);
        _server = new RoutePreviewServer(_document, _viewId);
        _overlay = new ViewportRouteOverlay(Enqueue, application.MainWindowHandle); _overlay.PointerChanged += PointerChanged;
        _recoveryWindow = new ViewportRecoveryWindow(Enqueue);
        _ = new WindowInteropHelper(_overlay) { Owner = application.MainWindowHandle };
        _ = new WindowInteropHelper(_recoveryWindow) { Owner = application.MainWindowHandle };
        _event = ExternalEvent.Create(this);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += Tick;
    }

    public static void Start(UIApplication application, ExistingPipeConnection source)
    {
        if (Current is not null) throw new InvalidOperationException("A 3D routing session is already active.");
        var session = new ViewportRouteSession(application, source);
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
            _source.ResolveFreeEnd(_document); // Navigation must never allow attachment to a changed/occupied source.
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
                candidate = _draft.Constrain(hit); return true;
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
                    case ViewportOperation.Undo: _draft.Undo(); redraw = true; break;
                    case ViewportOperation.Pick when request.Screen is { } screen:
                        if (!Project(screen, out var pick, out var pickError)) _message = pickError;
                        else
                        {
                            try
                            {
                                if (!XYZ.IsWithinLengthLimits(Feet(pick))) throw new ArgumentException("Point exceeds Revit's model coordinate limits.");
                                _draft.Accept(pick);
                                _message = "Point accepted. Tab changes the plane here; hold Space to navigate. Create commits the clicked route.";
                            }
                            catch (ArgumentException ex) { _message = ex.Message; }
                        }
                        redraw = true; break;
                    case ViewportOperation.Create when _draft.Points.Count >= 2:
                        // One explicit action commits only accepted points. Ignore queued duplicate Creates.
                        _requests.Clear();
                        _overlay.HideForApi();
                        try
                        {
                            if (RouteBuilder.Commit(application, _document, _options, _source, _draft.Points.Select(Feet).ToList(), requireConfirmation: false, showSuccessDialog: false))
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
            if (_pointer is { } pointer)
            {
                if (Project(pointer, out var projected, out var reason))
                {
                    cursor = projected;
                    try
                    {
                        _draft.Validate(projected);
                        if (!XYZ.IsWithinLengthLimits(Feet(projected))) throw new ArgumentException("Point exceeds Revit's model coordinate limits.");
                        valid = true;
                    }
                    catch (ArgumentException ex) { cursorMessage = ex.Message; }
                }
                else cursorMessage = reason;
            }
            if (cursor != _lastCandidate || valid != _lastCandidateValid) redraw = true;
            _lastCandidate = cursor; _lastCandidateValid = valid;
            var direction = _draft.Compass.Direction is { } locked ? CompassRouting.Label(locked) : $"Free · Ortho {(_draft.Ortho ? "on" : "off")}";
            _overlay.UpdateHud($"{ViewportPlanes.Label(_draft.Plane)} · {direction}",
                string.IsNullOrEmpty(cursorMessage) ? _message : cursorMessage,
                FormattableString.Invariant($"Source {_source.PipeId} · DN{_source.DiameterMm:0.##}\n{_draft.Points.Count} clicked points · Snap {_draft.SnapMm:0} mm\nLast XYZ {_draft.Anchor.X:0.##}, {_draft.Anchor.Y:0.##}, {_draft.Anchor.Z:0.##} mm") +
                (cursor is { } p ? FormattableString.Invariant($"\nCursor {p.X:0.##}, {p.Y:0.##}, {p.Z:0.##} mm") : ""), _draft.Plane, _draft.Points.Count);
            if (redraw)
            {
                _server.Update(ViewportGeometry.BuildPreview(_draft.Points, cursor, valid, _draft.Plane, _source.DiameterMm, Math.Max(_draft.SnapMm, 500)));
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

    private void EnterNavigation(bool recovery)
    {
        if (recovery) _overlay.StopNavigation();
        _navigating = true; _pointer = null; _lastCandidate = null; _lastCandidateValid = false; _draft.Compass.CancelPrefix(); _overlay.HideForApi();
        _server.Update(ViewportGeometry.BuildPreview(_draft.Points, null, false, _draft.Plane, _source.DiameterMm, Math.Max(_draft.SnapMm, 500)));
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
