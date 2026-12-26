using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class AutoDimensionCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        const string title = "SmoothRoute Auto Dimension";
        try
        {
            var ui = commandData.Application.ActiveUIDocument;
            if (ui is null || ui.Document.IsFamilyDocument)
            { TaskDialog.Show(title, "Open a Revit project first."); return Result.Cancelled; }
            if (ViewportRouteSession.Current is not null)
            { TaskDialog.Show(title, "Finish or cancel the active 3D route before using Auto Dimension."); return Result.Cancelled; }
            if (LabelSelectionSession.Current is not null)
            { TaskDialog.Show(title, "Finish or cancel the active 3D Labels panel before using Auto Dimension."); return Result.Cancelled; }
            if (ui.Document.IsReadOnly || ui.Document.IsReadOnlyFile || ui.Document.IsModifiable ||
                ui.Document.GetActiveEditMode() != EditModeType.None)
            { TaskDialog.Show(title, "Open an editable project and finish any active transaction or edit mode before using Auto Dimension."); return Result.Cancelled; }

            var settings = new AutoDimensionSettings();
            var window = new AutoDimensionWindow(commandData.Application.MainWindowHandle, settings);
            if (window.ShowDialog() != true) return Result.Cancelled;

            var activeView = settings.AllPlanViews ? null : ui.ActiveView as ViewPlan;
            if (!settings.AllPlanViews && activeView is null)
            {
                TaskDialog.Show(title, "Open a plan view (floor or ceiling plan) first, or choose \"All plan views\" in the Auto Dimension window.");
                return Result.Cancelled;
            }

            var result = AutoDimensionBuilder.Build(ui.Document, activeView, settings);
            ui.RefreshActiveView();
            TaskDialog.Show(title, result.Summary());
            return Result.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        catch (Exception ex)
        {
            message = "Auto Dimension failed: " + ex.Message;
            TaskDialog.Show(title, message);
            return Result.Failed;
        }
    }
}
