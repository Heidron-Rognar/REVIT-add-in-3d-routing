using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class ViewportRouteCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ExecuteViewport(commandData, ref message, extendExistingPipe: true);

    internal static Result ExecuteViewport(ExternalCommandData commandData, ref string message, bool extendExistingPipe)
    {
        var title = extendExistingPipe ? "SmoothRoute 3D Extend" : "SmoothRoute 3D Route";
        try
        {
            if (ViewportRouteSession.Current is { } existing)
            {
                // One session at a time; either command resumes it rather than losing its draft.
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
            if (extendExistingPipe)
            {
                var choice = new TaskDialog("3D Extend — connection mode")
                {
                    MainInstruction = "Where should the new route connect?",
                    MainContent = "Open end preserves the existing union/elbow workflow. Mid-pipe tee splits a straight pipe only when Create is clicked; the first branch segment must be perpendicular (90°). Same diameter/type/system are inherited. Existing fitting bodies, links and angled wyes are not supported.",
                    CommonButtons = TaskDialogCommonButtons.Cancel
                };
                choice.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Extend an open pipe end", "Union or elbow; click near the open endpoint.");
                choice.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Branch along a pipe — 90° tee", "Click an interior position. Splits the main and preserves both outer connections, or rolls everything back.");
                var selected = choice.Show();
                if (selected is not (TaskDialogResult.CommandLink1 or TaskDialogResult.CommandLink2)) return Result.Cancelled;
                IRoutePipeSource source = selected == TaskDialogResult.CommandLink2
                    ? MidPipeConnection.Pick(uiDocument) : ExistingPipeConnection.Pick(uiDocument);
                ViewportRouteSession.Start(commandData.Application, source);
            }
            else
            {
                var window = new RouteOptionsWindow(uiDocument.Document, useViewport: true);
                _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
                if (window.ShowDialog() != true || window.Options is not { } options) return Result.Cancelled;
                ViewportRouteSession.StartNew(commandData.Application, options);
            }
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

[Transaction(TransactionMode.Manual)]
public sealed class ViewportCreateCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ViewportRouteCommand.ExecuteViewport(commandData, ref message, extendExistingPipe: false);
}
