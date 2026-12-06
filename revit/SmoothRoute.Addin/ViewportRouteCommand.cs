using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class ViewportRouteCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ExecuteViewport(commandData, ref message);

    internal static Result ExecuteViewport(ExternalCommandData commandData, ref string message)
    {
        const string title = "SmoothRoute 3D Routing";
        try
        {
            if (LabelSelectionSession.Current is { } labelSelection)
            { labelSelection.ActivateInApi(); TaskDialog.Show(title, "Apply or cancel the current label selection before routing."); return Result.Cancelled; }
            if (ViewportRouteSession.Current is { } existing)
            {
                // One shared session: resume before showing choices so the current draft is never lost.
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
            var choice = new TaskDialog(title)
            {
                MainInstruction = "How do you want to start the 3D route?",
                MainContent = "All choices use the same viewport controls, preview and Create action. Pipe and round/rectangular duct connections inherit type/system/profile/dimensions. Conduits inherit type/level/diameter. Interior branches require a 90° first segment. Pipes follow the main Pipe Type’s Tee/Tap preference: Tee splits the main; Tap creates a takeoff without splitting. No edits until Create. Conduits have no system type; conduit tees are experimental and depend on Revit/content support. Cancel this dialog without changing the model.",
                CommonButtons = TaskDialogCommonButtons.Cancel
            };
            choice.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "New route", "Choose pipe/duct/conduit properties and click a standalone start point. No existing source required.");
            choice.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Connect to an open pipe / duct / conduit end", "Pick near a free endpoint; connect using a union or elbow.");
            choice.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Branch along pipe / duct / conduit — 90°", "Pick an interior point. Pipes: Tee/Tap from main type preferences. Ducts/conduits: tee. Preserve existing connections or roll back.");
            var selected = choice.Show();
            if (selected == TaskDialogResult.CommandLink1)
            {
                var window = new RouteOptionsWindow(uiDocument.Document, useViewport: true);
                _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
                if (window.ShowDialog() != true || window.Options is not { } options) return Result.Cancelled;
                ViewportRouteSession.StartNew(commandData.Application, options);
            }
            else if (selected is TaskDialogResult.CommandLink2 or TaskDialogResult.CommandLink3)
            {
                var source = MepSourcePicker.Pick(uiDocument, branch: selected == TaskDialogResult.CommandLink3);
                if (source is null) return Result.Cancelled;
                ViewportRouteSession.Start(commandData.Application, source);
            }
            else return Result.Cancelled;
            return Result.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        catch (Exception ex)
        {
            message = "Could not start the 3D viewport draft. No draft model elements were created.\n\n" + ex.Message;
            return Result.Failed;
        }
    }
}

// Compatibility alias for old command bindings; now opens the same unified start chooser.
[Transaction(TransactionMode.Manual)]
public sealed class ViewportCreateCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ViewportRouteCommand.ExecuteViewport(commandData, ref message);
}
