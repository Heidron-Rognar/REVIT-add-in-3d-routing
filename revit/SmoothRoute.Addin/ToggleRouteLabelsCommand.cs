using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SmoothRoute;

// No transaction, selection, deletion or confirmation: this is a display switch.
[Transaction(TransactionMode.ReadOnly)]
public sealed class ToggleRouteLabelsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            RouteAnnotationDisplay.SetVisible(!RouteAnnotationDisplay.Visible, commandData.Application);
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            message = "Could not refresh 3D label visibility: " + ex.Message;
            return Result.Failed;
        }
    }
}
