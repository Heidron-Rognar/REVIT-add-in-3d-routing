using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class TableCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        const string title = "SmoothRoute Tables";
        try
        {
            var ui = commandData.Application.ActiveUIDocument;
            if (ui is null || ui.Document.IsFamilyDocument)
            { TaskDialog.Show(title, "Open a Revit project first."); return Result.Cancelled; }
            if (ViewportRouteSession.Current is not null)
            { TaskDialog.Show(title, "Finish or cancel the active 3D route before using tables."); return Result.Cancelled; }
            if (LabelSelectionSession.Current is not null)
            { TaskDialog.Show(title, "Finish or cancel the active 3D Labels panel before using tables."); return Result.Cancelled; }
            if (ui.Document.IsReadOnly)
            { TaskDialog.Show(title, "The project is read-only."); return Result.Cancelled; }

            var action = ChooseAction();
            if (action is TableAction.None) return Result.Cancelled;
            if (action == TableAction.Create)
                return Create(commandData, ui, ref message);
            var picked = PickTable(ui);
            if (picked is null) return Result.Cancelled;
            var (controller, record) = picked.Value;
            if (action == TableAction.Delete)
            {
                TableRevitBuilder.Delete(ui.Document, controller, record);
                ui.Selection.SetElementIds(new List<ElementId>());
                ui.RefreshActiveView();
                TaskDialog.Show(title, "Deleted the table. One Undo restores it.");
                return Result.Succeeded;
            }
            return Edit(commandData, ui, controller, record, ref message);
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        catch (Exception ex)
        {
            message = "Table action failed: " + ex.Message;
            TaskDialog.Show(title, message);
            return Result.Failed;
        }
    }

    private static Result Create(ExternalCommandData commandData, UIDocument ui, ref string message)
    {
        var view = ui.ActiveView;
        if (!SupportsView(view))
        {
            TaskDialog.Show("SmoothRoute Tables", "Open an orthographic 3D, plan, section/elevation, drafting, or sheet view first.");
            return Result.Cancelled;
        }
        var setup = new TableSetupWindow(commandData.Application.MainWindowHandle);
        if (setup.ShowDialog() != true) return Result.Cancelled;
        var editor = new TableWindow(commandData.Application.MainWindowHandle, TableModel.Create(setup.Rows, setup.Columns));
        if (editor.ShowDialog() != true) return Result.Cancelled;
        XYZ origin;
        try { origin = ui.Selection.PickPoint(ObjectSnapTypes.None, "Pick the table's top-left corner. Esc cancels."); }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        var result = TableRevitBuilder.Create(ui.Document, view, origin, editor.Table);
        SelectResult(ui, result);
        ui.RefreshActiveView();
        TaskDialog.Show("SmoothRoute Tables",
            $"Created a {result.Rows} × {result.Columns} table in {view.Name}. " +
            (result.Kind == "Model"
                ? "The grid and vector text are saved model geometry; drag the selected table normally in Revit."
                : "The text and grid are saved in a detail group; drag the selected group normally in Revit.") +
            " Use Table → Edit existing table to revise it after saving and reopening.");
        return Result.Succeeded;
    }

    private static Result Edit(ExternalCommandData commandData, UIDocument ui, Element controller,
        TableRecord record, ref string message)
    {
        var ownerView = TableNative.View(ui.Document, record);
        if (ui.ActiveView.Id != ownerView.Id)
        {
            TaskDialog.Show("SmoothRoute Tables",
                $"Open the table's original view ({ownerView.Name}) before editing it. The table was created in that view.");
            return Result.Cancelled;
        }
        var model = TableSerialization.Restore(record.Table);
        var editor = new TableWindow(commandData.Application.MainWindowHandle, model, isEdit: true);
        if (editor.ShowDialog() != true) return Result.Cancelled;
        var result = TableRevitBuilder.Update(ui.Document, controller, record, editor.Table);
        SelectResult(ui, result);
        ui.RefreshActiveView();
        TaskDialog.Show("SmoothRoute Tables",
            $"Saved revisions to the {result.Rows} × {result.Columns} table. One Undo restores the previous table. " +
            "The table remains draggable in Revit and can be reopened for another revision.");
        return Result.Succeeded;
    }

    private static (Element Controller, TableRecord Record)? PickTable(UIDocument ui)
    {
        Reference reference;
        try { reference = ui.Selection.PickObject(ObjectType.Element, "Select a SmoothRoute table or one of its members. Esc cancels."); }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return null; }
        var selected = ui.Document.GetElement(reference.ElementId);
        var controller = TableStore.ResolveController(ui.Document, selected);
        if (controller is null)
        {
            TaskDialog.Show("SmoothRoute Tables", "That element is not a SmoothRoute table. Run the command again and select a table or its detail-group member.");
            return null;
        }
        var record = TableStore.Read(controller);
        if (record is null)
        {
            TaskDialog.Show("SmoothRoute Tables", "The selected table has no readable saved data. It may have been copied or damaged; create a new table instead.");
            return null;
        }
        return (controller, record);
    }

    private static TableAction ChooseAction()
    {
        var dialog = new TaskDialog("SmoothRoute Tables")
        {
            MainInstruction = "Create, revise, or delete a saved table",
            MainContent = "Tables can be placed in orthographic 3D views, 2D views, and sheets. After creation, drag the table in Revit and use Edit existing table for revisions.",
            CommonButtons = TaskDialogCommonButtons.Cancel
        };
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Create table", "Choose the initial rows and columns, enter cell text and alignment, then pick a top-left point.");
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Edit existing table", "Select a saved table or one of its detail-group members, then revise its cells, sizes, rows, or columns.");
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Delete table", "Select a saved table or one of its detail-group members and delete it with one Undo step.");
        return dialog.Show() switch
        {
            TaskDialogResult.CommandLink1 => TableAction.Create,
            TaskDialogResult.CommandLink2 => TableAction.Edit,
            TaskDialogResult.CommandLink3 => TableAction.Delete,
            _ => TableAction.None
        };
    }

    private static bool SupportsView(View? view) => view is not null && !view.IsTemplate &&
        (view is View3D { IsPerspective: false } or ViewPlan or ViewSection or ViewDrafting or ViewSheet);

    private static void SelectResult(UIDocument ui, TableBuildResult result)
    {
        try { ui.Selection.SetElementIds(new List<ElementId> { new(result.ElementId) }); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("SmoothRoute table selection: " + ex.Message); }
    }

    private enum TableAction { None, Create, Edit, Delete }
}
