using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class ViewportRouteCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            if (ViewportRouteSession.Current is { } existing)
            {
                existing.ResumeInApi(commandData.Application); return Result.Succeeded;
            }
            var uiDocument = commandData.Application.ActiveUIDocument;
            if (uiDocument is null || uiDocument.Document.IsFamilyDocument || uiDocument.Document.IsReadOnly)
            {
                TaskDialog.Show("SmoothRoute 3D Extend", "Open an editable Revit project first."); return Result.Cancelled;
            }
            if (uiDocument.ActiveView is not View3D { IsPerspective: false, IsTemplate: false })
            {
                TaskDialog.Show("SmoothRoute 3D Extend", "Open an ORTHOGRAPHIC 3D view (for example the default {3D} view), then run 3D Extend. Perspective views and floor plans are not supported by this experimental viewport input mode.");
                return Result.Cancelled;
            }
            var source = ExistingPipeConnection.Pick(uiDocument);
            ViewportRouteSession.Start(commandData.Application, source);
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
