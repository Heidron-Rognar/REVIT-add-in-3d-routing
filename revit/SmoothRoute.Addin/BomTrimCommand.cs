using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class BomTrimCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        const string title = "SmoothRoute — Floor BOM Trim";
        var applied = false;
        try
        {
            var application = commandData.Application;
            var ui = application.ActiveUIDocument;
            if (ui is null || ui.Document.IsFamilyDocument || ui.Document.IsReadOnly || ui.Document.IsModifiable)
            { TaskDialog.Show(title, "Open an editable BOM project COPY and finish any active edit first."); return Result.Cancelled; }
            if (ViewportRouteSession.Current is not null || LabelSelectionSession.Current is not null)
            { TaskDialog.Show(title, "Finish or cancel the current routing/label selection before trimming. Nothing has been changed."); return Result.Cancelled; }
            if (ui.ActiveView is not ViewSection view || view.IsTemplate ||
                view.ViewType is not (ViewType.Section or ViewType.Elevation) || Math.Abs(view.ViewDirection.Z) > 1e-6 ||
                Math.Abs(view.RightDirection.Z) > 1e-6 || !view.AreGraphicsOverridesAllowed())
            { TaskDialog.Show(title, "Open a straight vertical elevation or section view first (not a 3D/perspective, plan, detail or tilted section). The line defines a horizontal elevation cut across the WHOLE active project."); return Result.Cancelled; }
            var document = ui.Document;
            BomTrimCut cut; BomTrimSnapshot plan;
            // A native PickPoint needs a work plane. Both its temporary SketchPlane
            // and the cut-line preview are rolled back before any real model edit.
            using (var input = new TransactionGroup(document, "SmoothRoute — temporary BOM cut preview"))
            {
                if (input.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start temporary cut input.");
                try
                {
                    using (var setup = new Transaction(document, "Temporary cut work plane"))
                    {
                        if (setup.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not prepare cut input.");
                        var failures = BomTrimFailures.Configure(setup);
                        view.SketchPlane = SketchPlane.Create(document, Plane.CreateByNormalAndOrigin(view.ViewDirection, view.Origin));
                        failures.Commit(setup);
                    }
                    TaskDialog.Show(title, "On a separate BOM copy: click the cut elevation, then click across the view to draw its horizontal line. The second point sets line length only; its height is projected to the FIRST click's elevation.\n\nThis is an infinite horizontal cutting plane, not a limited fence. Next choose ABOVE or BELOW to keep and review the WHOLE-PROJECT impact. Esc cancels without saving any work plane or line.");
                    var first = ui.Selection.PickPoint(ObjectSnapTypes.None, "BOM cut: click the desired cut ELEVATION (first endpoint). Esc cancels.");
                    var second = ui.Selection.PickPoint(ObjectSnapTypes.None, "BOM cut: click across the view; height stays at the FIRST point. Esc cancels.");
                    var width = (second - first).DotProduct(view.RightDirection);
                    if (!double.IsFinite(width) || Math.Abs(width) <= document.Application.ShortCurveTolerance)
                        throw new ArgumentException("Cut-line endpoints are too close horizontally. Pick across the view, not vertically.");
                    using (var preview = new Transaction(document, "Temporary BOM cut line"))
                    {
                        if (preview.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not show the cut-line preview.");
                        var failures = BomTrimFailures.Configure(preview);
                        var curve = document.Create.NewDetailCurve(view, Line.CreateBound(first, first + view.RightDirection * width));
                        view.SetElementOverrides(curve.Id, new OverrideGraphicSettings().SetProjectionLineColor(new Color(255, 80, 80)).SetProjectionLineWeight(6));
                        failures.Commit(preview);
                    }
                    ui.RefreshActiveView();
                    var side = new TaskDialog(title)
                    {
                        MainInstruction = "Which side of the red line should remain?",
                        MainContent = "This applies to the entire active project, including hidden/cropped geometry—not only objects hit by the visible line. Repeat at the other boundary to keep one floor band. Unsupported affected objects stay intact and are marked yellow in this view where possible.",
                        CommonButtons = TaskDialogCommonButtons.Cancel
                    };
                    side.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Keep ABOVE — remove below");
                    side.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Keep BELOW — remove above");
                    var choice = side.Show();
                    if (choice is not (TaskDialogResult.CommandLink1 or TaskDialogResult.CommandLink2)) return Result.Cancelled;
                    cut = new(first.Z, choice == TaskDialogResult.CommandLink1 ? BomTrimSide.Above : BomTrimSide.Below);
                    plan = BomTrimReader.Read(document, cut);
                    if (plan.Items.Count == 0) { TaskDialog.Show(title, "No affected model candidates. Nothing will be changed."); return Result.Cancelled; }
                    var window = new BomTrimWindow(Summary(cut, plan), plan.Items.Select(i => new BomTrimResultRow(i.Id, i.Category, i.Name, i.Proposed, i.Reason)), true);
                    _ = new WindowInteropHelper(window) { Owner = application.MainWindowHandle };
                    if (window.ShowDialog() != true) return Result.Cancelled;
                }
                finally
                {
                    if (input.GetStatus() == TransactionStatus.Started && input.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Could not restore the original work plane/preview. No BOM cut was applied.");
                }
            }
            if (!document.IsValidObject || application.ActiveUIDocument is not { } active || !active.Document.Equals(document) || active.ActiveView.Id != view.Id)
                throw new InvalidOperationException("Active project/view changed. Run the tool again; no BOM cut was applied.");
            var fresh = BomTrimReader.Read(document, cut);
            if (fresh.Kept != plan.Kept || fresh.Protected != plan.Protected || !fresh.Items.SequenceEqual(plan.Items))
                throw new InvalidOperationException("Model changed after review. Run the tool again; no BOM cut was applied.");
            var results = BomTrimOperation.Apply(document, view, cut, fresh);
            applied = true;
            RouteAnnotationDisplay.Invalidate(); ui.RefreshActiveView();
            var resultSummary = "Cut applied. " + string.Join(" · ", results.GroupBy(r => r.Status).Select(g => $"{g.Key}: {g.Count():N0}"));
            var resultWindow = new BomTrimWindow(resultSummary, results, false);
            _ = new WindowInteropHelper(resultWindow) { Owner = application.MainWindowHandle };
            resultWindow.ShowDialog();
            return Result.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return applied ? Result.Succeeded : Result.Cancelled; }
        catch (Exception ex)
        {
            if (applied)
            {
                TaskDialog.Show(title, "The cut was committed, but displaying its results failed. Use one Undo if needed. " + ex.Message);
                return Result.Succeeded;
            }
            message = "Floor BOM Trim did not complete: " + ex.Message; return Result.Failed;
        }
    }
    private static string Summary(BomTrimCut cut, BomTrimSnapshot plan) =>
        $"Keep {cut.Side.ToString().ToUpperInvariant()} · cut at internal Z {cut.Elevation * 304.8:0.###} mm (not a displayed shared/project elevation). " +
        $"Proposed: {plan.Items.Count(i => i.Action == BomTrimAction.TrimRun):N0} native pipe/duct splits, " +
        $"{plan.Items.Count(i => i.Action == BomTrimAction.DeleteOutside):N0} outside deletions, {plan.Items.Count(i => i.Action == BomTrimAction.Review):N0} leave/yellow reviews. " +
        $"{plan.Kept:N0} inside candidates untouched; {plan.Protected:N0} datum/annotation/nonphysical instances excluded.";
}
