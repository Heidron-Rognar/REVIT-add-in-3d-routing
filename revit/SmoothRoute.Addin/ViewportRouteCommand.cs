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
                var source = ExistingPipeConnection.Pick(uiDocument);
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
