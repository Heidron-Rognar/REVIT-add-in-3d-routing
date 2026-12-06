using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace SmoothRoute;

internal sealed class LabelSelectionSession : IExternalEventHandler
{
    public static LabelSelectionSession? Current { get; private set; }
    private readonly UIApplication _application;
    private readonly Document _document;
    private readonly ElementId _viewId;
    private readonly bool _add;
    private readonly ExternalEvent _event;
    private readonly LabelSelectionWindow _window;
    private bool _pending, _cancel, _stopped, _executing;
    private long _nextRead;
    private const int MaximumSelection = 10000;

    private LabelSelectionSession(UIApplication application, bool add)
    {
        _application = application; _document = application.ActiveUIDocument.Document;
        _viewId = application.ActiveUIDocument.ActiveView.Id; _add = add;
        _event = ExternalEvent.Create(this);
        _window = new LabelSelectionWindow(add, Request);
        _ = new WindowInteropHelper(_window) { Owner = application.MainWindowHandle };
    }
    public static void Start(UIApplication application, bool add)
    {
        if (Current is not null) { Current.ActivateInApi(); return; }
        var session = new LabelSelectionSession(application, add); Current = session;
        try
        {
            application.Idling += session.Idle;
            application.ViewActivated += session.Activated;
            application.Application.DocumentClosing += session.Closing;
            session.RefreshCount(); session.ActivateInApi();
        }
        catch { session.StopInApi(); throw; }
    }
    public string GetName() => "SmoothRoute apply current label selection";
    public void ActivateInApi() { if (!_stopped) { _window.Show(); _window.Activate(); } }
    private bool SameView() => _document.IsValidObject && _application.ActiveUIDocument is { } ui &&
        ui.Document.Equals(_document) && ui.ActiveView.Id == _viewId;
    private void Request(bool cancel)
    {
        if (_stopped) return;
        if (cancel) _cancel = true;
        if (_pending) return; // a queued Cancel takes priority over the pending Apply
        _pending = true; _window.DisableApply();
        try
        {
            var result = _event.Raise();
            if (result is not (ExternalEventRequest.Accepted or ExternalEventRequest.Pending))
            { _pending = false; _window.SetError("Revit is busy. Finish the active command, then try Apply again."); }
        }
        catch (Exception ex) { _pending = false; _window.SetError(ex.Message); }
    }
    private void Idle(object? sender, IdlingEventArgs e)
    {
        if (_stopped || _executing) return;
        if (_cancel || !SameView()) { StopInApi(); return; }
        if (_pending || Environment.TickCount64 < _nextRead) return;
        _nextRead = Environment.TickCount64 + 200;
        try { RefreshCount(); }
        catch (Exception ex) { _window.UpdateCount(0, 0, false, "Selection unavailable."); _window.SetError(ex.Message); }
    }
    private List<Element> Selection(out int skipped)
    {
        var ids = _application.ActiveUIDocument.Selection.GetElementIds();
        if (ids.Count > MaximumSelection) throw new InvalidOperationException($"Select at most {MaximumSelection:N0} items; nothing has been applied.");
        var supported = ids.Select(_document.GetElement).Where(e => e is not null && RouteAnnotationStore.Supported(e)).ToList();
        skipped = ids.Count - supported.Count; return supported;
    }
    private void RefreshCount()
    {
        var selection = Selection(out var skipped);
        _window.UpdateCount(selection.Count, skipped, !_pending && !_document.IsReadOnly && !_document.IsModifiable);
    }
    public void Execute(UIApplication application)
    {
        if (_stopped || _executing) return;
        _executing = true;
        var committed = false;
        try
        {
            if (_cancel || !SameView()) { StopInApi(); return; }
            if (_document.IsReadOnly || _document.IsModifiable) throw new InvalidOperationException("Finish the active model edit and use an editable project before applying labels.");
            var selected = Selection(out _); // re-read CURRENT selection, never a stale Idling snapshot
            if (selected.Count == 0) throw new ArgumentException("Select at least one native straight pipe, duct or conduit first.");
            using (var transaction = new Transaction(_document, _add ? "SmoothRoute — Add 3D labels" : "SmoothRoute — Remove 3D labels"))
            {
                if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start the label transaction.");
                var failures = new MembershipFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                    .SetFailuresPreprocessor(failures).SetClearAfterRollback(true).SetForcedModalHandling(true));
                foreach (var element in selected) RouteAnnotationStore.Set(element, _add);
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit did not commit the label change. " + string.Join("; ", failures.Messages));
            }
            committed = true;
            RouteAnnotationDisplay.Invalidate();
            StopInApi(); // successful Apply/Enter ends immediately; no extra success/OK dialog
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("SmoothRoute label selection: " + ex);
            if (!_stopped)
            {
                _window.SetError((committed ? "Labels were saved, but panel cleanup failed. " : "Labels were not applied. ") + ex.Message);
                _window.Activate();
            }
        }
        finally
        {
            _pending = false; _executing = false;
            if (!_stopped)
            {
                try { RefreshCount(); }
                catch (Exception ex) { _window.UpdateCount(0, 0, false, "Selection unavailable."); _window.SetError(ex.Message); }
            }
        }
    }
    private void Activated(object? sender, ViewActivatedEventArgs e) { if (!SameView()) StopInApi(); }
    private void Closing(object? sender, DocumentClosingEventArgs e) { if (e.Document.Equals(_document)) StopInApi(); }
    public void StopInApi()
    {
        if (_stopped) return;
        _stopped = true; if (ReferenceEquals(Current, this)) Current = null;
        _application.Idling -= Idle; _application.ViewActivated -= Activated;
        _application.Application.DocumentClosing -= Closing;
        try { _window.CloseFromApi(); }
        finally
        {
            // Do not dispose the ExternalEvent from inside its own Execute callback.
            if (_executing) _window.Dispatcher.BeginInvoke(new Action(() => _event.Dispose()));
            else _event.Dispose();
        }
    }
    private sealed class MembershipFailures : IFailuresPreprocessor
    {
        public List<string> Messages { get; } = new();
        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            foreach (var failure in accessor.GetFailureMessages()) Messages.Add(failure.GetDescriptionText());
            // No silent warning deletion, asynchronous pending commit or partial success.
            // Even warnings abort this membership-only edit and are reported in the panel.
            return Messages.Count > 0 ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }
    }
}
