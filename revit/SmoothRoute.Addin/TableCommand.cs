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
            if (ui.Document.IsReadOnly || ui.Document.IsModifiable)
            { TaskDialog.Show(title, "Open an editable project and finish any active transaction or edit mode first."); return Result.Cancelled; }
            if (ui.Document.GetActiveEditMode() != EditModeType.None)
            { TaskDialog.Show(title, "Finish the active Revit edit mode before using tables."); return Result.Cancelled; }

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
        try { origin = PickOrigin(ui, view); }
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
            TaskDialog.Show("SmoothRoute Tables", "That element is not a SmoothRoute table. Run the command again and select a table or one of its group members.");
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

    private static XYZ PickOrigin(UIDocument ui, View view)
    {
        const string prompt = "Pick the table's top-left corner. Esc cancels.";
        var document = ui.Document;
        XYZ planeOrigin;
        if (view is View3D)
        {
            var uiView = ui.GetOpenUIViews().FirstOrDefault(item => item.ViewId == view.Id)
                ?? throw new InvalidOperationException("The active 3D viewport is no longer open.");
            var corners = uiView.GetZoomCorners();
            planeOrigin = new XYZ((corners[0].X + corners[1].X) / 2,
                (corners[0].Y + corners[1].Y) / 2, (corners[0].Z + corners[1].Z) / 2);
        }
        else
        {
            planeOrigin = view.Origin ?? throw new InvalidOperationException("The view has no picking origin.");
        }

        // PickPoint uses the active work plane. Model views need a temporary
        // view-aligned sketch plane. Sheets cannot have a sketch plane, so Revit's
        // temporary-detail-curve workaround keeps a valid input guide during the
        // pick. The whole group is rolled back after the point has been returned.
        using var input = new TransactionGroup(document, "SmoothRoute — temporary table input plane");
        if (input.Start() != TransactionStatus.Started)
            throw new InvalidOperationException("Could not prepare the table pick. Finish the active edit and retry.");
        try
        {
            using (var setup = new Transaction(document, "Temporary table input geometry"))
            {
                if (setup.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Could not create the temporary table input geometry.");
                if (view is ViewSheet)
                {
                    var guide = document.Create.NewDetailCurve(view,
                        Line.CreateBound(new XYZ(0, 0, 0), new XYZ(0.1, 0, 0)));
                    if (guide is null) throw new InvalidOperationException("Revit could not create the temporary sheet pick guide.");
                }
                else
                {
                    view.SketchPlane = SketchPlane.Create(document,
                        Plane.CreateByNormalAndOrigin(view.ViewDirection, planeOrigin));
                }
                if (setup.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Could not commit the temporary table input geometry.");
            }
            var picked = ui.Selection.PickPoint(ObjectSnapTypes.None, prompt);
            if (ui.ActiveView.Id != view.Id)
                throw new InvalidOperationException("The active view changed during the table pick. Restart the command.");
            var normal = view.ViewDirection.Normalize();
            // Keep the table in the view plane even if an old work plane had a
            // different orientation or a snapped element supplied another depth.
            return picked - normal * (picked - planeOrigin).DotProduct(normal);
        }
        finally
        {
            if (input.GetStatus() == TransactionStatus.Started &&
                input.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not restore the original view input state. Do not save the project; reopen it and retry.");
        }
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
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Edit existing table", "Select a saved table or one of its group members, then revise its cells, text styles, sizes, rows, or columns.");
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
