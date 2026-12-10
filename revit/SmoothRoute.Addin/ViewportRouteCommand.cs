using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SmoothRoute;

internal enum ViewportStartMode { Smart, NewRoute, OpenEnd, Branch }

[Transaction(TransactionMode.Manual)]
public sealed class ViewportRouteCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ExecuteViewport(commandData, ref message);

    // The ribbon's main 3D Routing button is Smart start with no dialog: one
    // viewport pick decides between a free end, an interior branch position and
    // an equipment connector. New route and the explicit end/branch overrides
    // live on the same split button's drop-down and call this with another mode.
    internal static Result ExecuteViewport(ExternalCommandData commandData, ref string message,
        ViewportStartMode mode = ViewportStartMode.Smart)
    {
        const string title = "SmoothRoute 3D Routing";
        try
        {
            if (LabelSelectionSession.Current is { } labelSelection)
            { labelSelection.ActivateInApi(); TaskDialog.Show(title, "Apply or cancel the current label selection before routing."); return Result.Cancelled; }
            if (ViewportRouteSession.Current is { } existing)
            {
                // One shared session: resume before any pick so the current draft is never lost.
                existing.ResumeInApi(commandData.Application); return Result.Succeeded;
            }
            var uiDocument = commandData.Application.ActiveUIDocument;
            if (uiDocument is null || uiDocument.Document.IsFamilyDocument || uiDocument.Document.IsReadOnly)
            {
                TaskDialog.Show(title, "Open an editable Revit project first."); return Result.Cancelled;
            }
            if (uiDocument.ActiveView is not View3D { IsPerspective: false, IsTemplate: false })
            {
                TaskDialog.Show(title, "Open an ORTHOGRAPHIC 3D view (for example the default {3D} view), then run this command. Perspective views and floor plans are not supported by viewport routing.");
                return Result.Cancelled;
            }
            return mode switch
            {
                ViewportStartMode.NewRoute => StartNewRoute(commandData, uiDocument),
                ViewportStartMode.OpenEnd => StartExisting(commandData, uiDocument, branch: false),
                ViewportStartMode.Branch => StartExisting(commandData, uiDocument, branch: true),
                _ => StartSmart(commandData, uiDocument)
            };
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        catch (Exception ex)
        {
            message = "Could not start the 3D viewport draft. No draft model elements were created.\n\n" + ex.Message;
            return Result.Failed;
        }
    }

    private static Result StartSmart(ExternalCommandData commandData, UIDocument uiDocument)
    {
        var auto = PickSmartStart(uiDocument);
        if (auto is null)
        {
            // Esc at the pick is the request for a standalone route. The first time it happens
            // the user is asked once, and the answer is remembered for the session.
            if (StartPreference.Esc == EscStartPreference.NewRouteOnEsc)
                return StartNewRoute(commandData, uiDocument);
            return StartPreference.Esc == EscStartPreference.Unasked && MepSourcePicker.EscRequested
                && AskOnEscOnce() == EscStartPreference.NewRouteOnEsc
                ? StartNewRoute(commandData, uiDocument)
                : Result.Cancelled;
        }
        return ApplySmartStart(commandData, uiDocument, auto);
    }

    // One pick, no dialog: a free end, a run interior or an equipment family decides the start.
    // Esc comes back as null with MepSourcePicker.EscRequested set, because the permissive pick
    // filter is what lets the native pick cancel cleanly instead of rejecting Esc.
    private static AutoPick? PickSmartStart(UIDocument uiDocument)
    {
        MepSourcePicker.ResetEscRequested();
        return MepSourcePicker.PickAutoAllowingEsc(uiDocument);
    }

    private static TaskDialogResult AskNewRouteOnEsc()
    {
        var dialog = new TaskDialog("SmoothRoute — New route?")
        {
            MainInstruction = "Start a standalone New route?",
            MainContent = "You cancelled the pick instead of choosing a pipe/duct/conduit end, a run "
                + "interior, or equipment. Yes opens the route properties window and starts a standalone "
                + "pipe, duct or conduit route with no existing run to connect to.\n\n"
                + "No cancels this session. The same start stays available any time from the 3D Routing arrow.",
            CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
            // Yes is the default: the whole point is that Esc leads somewhere, so an accidental Esc
            // still shows the properties window where the user can cancel again at no cost.
            DefaultButton = TaskDialogResult.Yes,
            AllowCancellation = true
        };
        return dialog.Show();
    }

    // Runs once per session so the offer can be declined for good without disabling the path
    // for good: "No" is remembered as Never, a dismissed dialog leaves it askable.
    private static EscStartPreference AskOnEscOnce()
    {
        if (StartPreference.HasOfferedThisSession) return StartPreference.Esc;
        StartPreference.HasOfferedThisSession = true;
        return StartPreference.Esc = AskNewRouteOnEsc() switch
        {
            TaskDialogResult.Yes => EscStartPreference.NewRouteOnEsc,
            TaskDialogResult.No => EscStartPreference.Never,
            _ => EscStartPreference.AskAgain
        };
    }

    private static Result ApplySmartStart(ExternalCommandData commandData, UIDocument uiDocument, AutoPick auto)
    {
        if (auto.Family is { } familyPick)
        {
            // Dialog-free: the connector decides category/system/size, the project
            // supplies the last-used (or first matching) type and the nearest level.
            // Only if that cannot be derived (no matching type/system, odd family)
            // does the explicit properties window appear as a fallback.
            RouteOptions? familyOptions = null;
            try
            {
                // The port rarely fixes a system type, and the project may hold several. Ask once
                // when the answer is genuinely ambiguous; otherwise keep the dialog-free start.
                if (!FamilySystemChooser.TryAsk(uiDocument.Document, familyPick,
                        RouteDefaults.RememberedSystem(familyPick.IsPipe), commandData.Application.MainWindowHandle, out var systemType))
                    return Result.Cancelled;
                familyOptions = RouteDefaults.ForFamily(uiDocument.Document, familyPick, systemType);
            }
            catch (ArgumentException) { /* fall back to the properties window below */ }
            if (familyOptions is null)
            {
                var familyWindow = new RouteOptionsWindow(uiDocument.Document, useViewport: true, familyPick: familyPick);
                _ = new WindowInteropHelper(familyWindow) { Owner = commandData.Application.MainWindowHandle };
                if (familyWindow.ShowDialog() != true || familyWindow.Options is not { } chosen) return Result.Cancelled;
                familyOptions = chosen;
            }
            ViewportRouteSession.Start(commandData.Application, familyPick, familyOptions);
            return Result.Succeeded;
        }
        if (auto.Source is not { } autoSource) return Result.Cancelled;
        ViewportRouteSession.Start(commandData.Application, autoSource);
        return Result.Succeeded;
    }

    private static Result StartNewRoute(ExternalCommandData commandData, UIDocument uiDocument)
    {
        var window = new RouteOptionsWindow(uiDocument.Document, useViewport: true);
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        if (window.ShowDialog() != true || window.Options is not { } options) return Result.Cancelled;
        ViewportRouteSession.StartNew(commandData.Application, options);
        return Result.Succeeded;
    }

    private static Result StartExisting(ExternalCommandData commandData, UIDocument uiDocument, bool branch)
    {
        if (MepSourcePicker.Pick(uiDocument, branch, allow45: branch) is not { } source) return Result.Cancelled;
        ViewportRouteSession.Start(commandData.Application, source);
        return Result.Succeeded;
    }
}

// Compatibility alias for old command bindings; now the same dialog-free smart start.
[Transaction(TransactionMode.Manual)]
public sealed class ViewportCreateCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ViewportRouteCommand.ExecuteViewport(commandData, ref message);
}

// Split-button entries for the start modes that are not the default smart pick.
[Transaction(TransactionMode.Manual)]
public sealed class ViewportNewRouteCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ViewportRouteCommand.ExecuteViewport(commandData, ref message, ViewportStartMode.NewRoute);
}

[Transaction(TransactionMode.Manual)]
public sealed class ViewportOpenEndCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ViewportRouteCommand.ExecuteViewport(commandData, ref message, ViewportStartMode.OpenEnd);
}

[Transaction(TransactionMode.Manual)]
public sealed class ViewportBranchCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ViewportRouteCommand.ExecuteViewport(commandData, ref message, ViewportStartMode.Branch);
}
