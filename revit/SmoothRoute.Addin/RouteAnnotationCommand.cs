using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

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
            if(LabelSelectionSession.Current is { } pending){pending.ActivateInApi();return Result.Succeeded;}
            if(ViewportRouteSession.Current is not null){TaskDialog.Show(title,"Finish or cancel the active 3D route first. Live dimensions, text color and Keep labels are in its routing panel.");return Result.Cancelled;}
            var dialog=new TaskDialog(title)
            {
                MainInstruction="Element-linked 3D measurements",
                MainContent="Screen-facing custom add-in display in orthographic 3D views, not native Revit dimensions or tags. Length-only text and a solid nearby line follow each straight pipe, duct or conduit; no leader, elevation or size block. Save the project to retain membership. At most 24 near-screen labels / 8,000 strokes display at once, from a bounded 512-owner snapshot. Not intended for sheets or export. " +
                    (RouteAnnotationDisplay.LastError is { } error?"\nLast display error: "+error:""),
                CommonButtons=TaskDialogCommonButtons.Cancel
            };
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Add / refresh labels","Select straight segments normally in Revit, then Enter in the Apply labels panel. One Undo; no native Finish step.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Remove labels","Select segments, then Enter in the Remove labels panel. Removes label membership, never MEP elements. One Undo.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3,RouteAnnotationDisplay.Visible?"Turn 3D labels OFF":"Turn 3D labels ON","Session-wide live + saved display toggle only; does not change saved element membership.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink4,"Dimension text color", "Choose the font color for live and saved 3D dimensions. Display-only for this Revit session; solid lines are unchanged.");
            var choice=dialog.Show();
            if(choice==TaskDialogResult.CommandLink4)
            {
                var colors = new AnnotationColorWindow(commandData.Application.MainWindowHandle, RouteAnnotationDisplay.TextColor);
                if(colors.ShowDialog()!=true)return Result.Cancelled;
                RouteAnnotationDisplay.SetTextColor(colors.SelectedColor, commandData.Application);return Result.Succeeded;
            }
            if(choice==TaskDialogResult.CommandLink3)
            {
                RouteAnnotationDisplay.SetVisible(!RouteAnnotationDisplay.Visible, commandData.Application);return Result.Succeeded;
            }
            if(choice is not (TaskDialogResult.CommandLink1 or TaskDialogResult.CommandLink2))return Result.Cancelled;
            if(ui.Document.IsReadOnly)throw new InvalidOperationException("The project is read-only.");
            LabelSelectionSession.Start(commandData.Application, choice==TaskDialogResult.CommandLink1);
            return Result.Succeeded;
        }
        catch(Autodesk.Revit.Exceptions.OperationCanceledException){return Result.Cancelled;}
        catch(Exception ex){message="3D label action failed: "+ex.Message;return Result.Failed;}
    }
}
