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
            // Choosing New route explicitly from the ribbon means the user has stopped needing the
            // Esc question: retire it for the session instead of asking again next time. Only after
            // the view/document checks, so a failed start does not silently disable the offer.
            if (mode == ViewportStartMode.NewRoute &&
                commandData.Application.ActiveUIDocument is { } active &&
                !active.Document.IsFamilyDocument && !active.Document.IsReadOnly &&
                active.ActiveView is View3D { IsPerspective: false, IsTemplate: false })
                StartPreference.StopAsking(EscStartPreference.NewRouteOnEsc);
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
        if (auto is not null) return ApplySmartStart(commandData, uiDocument, auto);
        // Esc: a remembered choice acts silently, otherwise ask. Asking by default matters — a
        // single remembered answer that suppresses the question is what made it look like the
        // command no longer offered a new route at all.
        var choice = StartPreference.Esc == EscStartPreference.Ask
            ? AskNewRouteOrCancel()
            : StartPreference.Esc;
        return choice == EscStartPreference.NewRouteOnEsc
            ? StartNewRoute(commandData, uiDocument)
            : Result.Cancelled;
    }

    // One pick, no dialog: a free end, a run interior or an equipment family decides the start.
    // Esc comes back as null with MepSourcePicker.EscRequested set, because the permissive pick
    // filter is what lets the native pick cancel cleanly instead of rejecting Esc.
    private static AutoPick? PickSmartStart(UIDocument uiDocument)
    {
        MepSourcePicker.ResetEscRequested();
        return MepSourcePicker.PickAutoAllowingEsc(uiDocument);
    }

    // Yes / No / Cancel, where Cancel means "keep asking me next time" and is the dialog's Esc or X.
    // Yes and No each offer a one-time opt-out so the question can be retired deliberately rather
    // than silently.
    private static EscStartPreference AskNewRouteOrCancel()
    {
        var dialog = new TaskDialog("SmoothRoute — New route?")
        {
            MainInstruction = "Start a standalone New route?",
            MainContent = "You cancelled the pick instead of choosing a pipe/duct/conduit end, a run "
                + "interior, or equipment. Yes opens the route properties window and starts a standalone "
                + "pipe, duct or conduit route with no existing run to connect to.\n\n"
                + "No cancels this session. The same start stays available any time from the 3D Routing arrow.",
            CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No | TaskDialogCommonButtons.Cancel,
            // Yes is the default: the whole point is that Esc leads somewhere, and the properties
            // window can be cancelled there at no cost.
            DefaultButton = TaskDialogResult.Yes,
            AllowCancellation = true
        };
        var answer = dialog.Show();
        if (answer is not (TaskDialogResult.Yes or TaskDialogResult.No)) return EscStartPreference.Ask;
        var preference = answer == TaskDialogResult.Yes ? EscStartPreference.NewRouteOnEsc : EscStartPreference.Never;
        // Ask once, in the same dialog flow, whether to keep asking. Default is to keep asking.
        var remember = new TaskDialog("SmoothRoute — Ask again?")
        {
            MainInstruction = answer == TaskDialogResult.Yes
                ? "Always start a New route on Esc from now on?"
                : "Stop offering a New route on Esc for this session?",
            MainContent = "Choose Yes to stop asking and apply this answer automatically until Revit is "
                + "restarted. Choose No (or cancel) to be asked again the next time you press Esc. "
                + "The 3D Routing arrow always offers New route regardless.",
            CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
            DefaultButton = TaskDialogResult.No,
            AllowCancellation = true
        };
        return remember.Show() == TaskDialogResult.Yes ? preference : EscStartPreference.Ask;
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
