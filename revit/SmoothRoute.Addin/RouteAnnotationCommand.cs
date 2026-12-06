using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class RouteAnnotationCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        const string title="SmoothRoute 3D Labels";
        try
        {
            var ui=commandData.Application.ActiveUIDocument;
            if(ui is null || ui.Document.IsFamilyDocument){TaskDialog.Show(title,"Open a Revit project first.");return Result.Cancelled;}
            if(ViewportRouteSession.Current is not null){TaskDialog.Show(title,"Finish or cancel the active 3D route first. Live dimensions and Keep labels are in its routing panel.");return Result.Cancelled;}
            var dialog=new TaskDialog(title)
            {
                MainInstruction="Element-linked 3D measurements",
                MainContent="Screen-facing custom add-in display in orthographic 3D views, not native Revit dimensions or tags. Length-only text and a solid nearby line follow each straight pipe, duct or conduit; no leader, elevation or size block. Save the project to retain membership. At most 24 near-screen labels / 8,000 strokes display at once, from a bounded 512-owner snapshot. Not intended for sheets or export. " +
                    (RouteAnnotationDisplay.LastError is { } error?"\nLast display error: "+error:""),
                CommonButtons=TaskDialogCommonButtons.Cancel
            };
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Add / refresh labels","Uses supported preselected elements, or prompts you to select native straight segments. One Undo.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Remove labels","Removes saved label membership from selected segments, not the actual MEP elements. One Undo.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3,RouteAnnotationDisplay.Visible?"Turn 3D labels OFF":"Turn 3D labels ON","Session-wide live + saved display toggle only; does not change saved element membership.");
            var choice=dialog.Show();
            if(choice==TaskDialogResult.CommandLink3)
            {
                RouteAnnotationDisplay.SetVisible(!RouteAnnotationDisplay.Visible, commandData.Application);return Result.Succeeded;
            }
            if(choice is not (TaskDialogResult.CommandLink1 or TaskDialogResult.CommandLink2))return Result.Cancelled;
            if(ui.Document.IsReadOnly)throw new InvalidOperationException("The project is read-only.");
            var selected=ui.Selection.GetElementIds().Select(ui.Document.GetElement).Where(e=>e is not null && RouteAnnotationStore.Supported(e)).ToList();
            if(selected.Count==0)
                selected=ui.Selection.PickObjects(ObjectType.Element,new SegmentFilter(),"Select native straight pipes, ducts or conduits; Finish when ready")
                    .Select(r=>ui.Document.GetElement(r.ElementId)).DistinctBy(e=>e.Id).ToList();
            if(selected.Count==0)return Result.Cancelled;
            var add=choice==TaskDialogResult.CommandLink1;
            using var transaction=new Transaction(ui.Document,add?"SmoothRoute — Add 3D labels":"SmoothRoute — Remove 3D labels");
            if(transaction.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Could not start the label transaction.");
            foreach(var element in selected)RouteAnnotationStore.Set(element,add);
            if(transaction.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit did not commit the label changes.");
            RouteAnnotationDisplay.Invalidate();
            TaskDialog.Show(title,$"{(add?"Added/refreshed":"Removed")} labels on {selected.Count} segment(s)."+
                "\nView saved labels in an orthographic 3D view with SmoothRoute loaded. Save the project to keep this change. Use Labels ON/OFF on the ribbon to control display. Undo once reverses membership changes. Mixed selections skip unsupported elements; linked elements are not supported.");
            return Result.Succeeded;
        }
        catch(Autodesk.Revit.Exceptions.OperationCanceledException){return Result.Cancelled;}
        catch(Exception ex){message="3D label action failed: "+ex.Message;return Result.Failed;}
    }
    private sealed class SegmentFilter:ISelectionFilter
    {
        public bool AllowElement(Element element)=>RouteAnnotationStore.Supported(element);
        public bool AllowReference(Reference reference,XYZ position)=>false;
    }
}
