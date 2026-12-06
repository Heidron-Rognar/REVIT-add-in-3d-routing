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
            { TaskDialog.Show(title, "Open a straight vertical elevation or section view first (not a 3D/perspective, plan, detail or tilted section). The line defines a horizontal elevation cut across eligible straight pipes, ducts and conduits in the active project only."); return Result.Cancelled; }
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
                    var source = new TaskDialog(title)
                    {
                        MainInstruction = "Choose the cut elevation (STRAIGHTS ONLY)",
                        MainContent = "Use a separate BOM copy. Only straight native pipes, ducts and conduits can be trimmed/deleted. Fittings, accessories and all other objects are excluded; no yellow recoloring. The plane still affects hidden straights throughout the active project. After the first snap, a live red horizontal line follows your mouse; click to set its span. Esc cancels.",
                        CommonButtons = TaskDialogCommonButtons.Cancel
                    };
                    source.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Snap to model edge / point", "Native endpoint, midpoint, intersection and nearest-edge snaps. The first snapped height is locked.");
                    source.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Pick an exact reference Level", "Click a native level line/bubble. Uses the level's exact project elevation, independent of shared elevation labels.");
                    var inputChoice = source.Show();
                    if (inputChoice is not (TaskDialogResult.CommandLink1 or TaskDialogResult.CommandLink2)) return Result.Cancelled;
                    XYZ first; Level? level = null;
                    if (inputChoice == TaskDialogResult.CommandLink2)
                    {
                        var reference = ui.Selection.PickObject(ObjectType.Element, new LevelFilter(), "BOM cut: pick the reference LEVEL line or bubble. Esc cancels.");
                        level = document.GetElement(reference.ElementId) as Level ?? throw new InvalidOperationException("The selected level is no longer available.");
                        first = XYZ.Zero; // positioned at the viewport center at the level's exact Z below
                    }
                    else
                    {
                        const ObjectSnapTypes snaps = ObjectSnapTypes.Endpoints | ObjectSnapTypes.Midpoints | ObjectSnapTypes.Intersections | ObjectSnapTypes.Nearest | ObjectSnapTypes.Points;
                        first = ui.Selection.PickPoint(snaps, "BOM cut: SNAP the first point to an edge/endpoint. Its elevation will be locked. Esc cancels.");
                    }
                    if (ui.ActiveView.Id != view.Id) throw new InvalidOperationException("The active view changed during the elevation pick. Restart the command.");
                    var uiView = ui.GetOpenUIViews().FirstOrDefault(v => v.ViewId == view.Id)
                        ?? throw new InvalidOperationException("The elevation/section viewport is no longer open.");
                    var rectangle = uiView.GetWindowRectangle(); var corners = uiView.GetZoomCorners();
                    var bounds = new ScreenBounds(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
                    var right = view.RightDirection; var up = view.UpDirection;
                    var u0 = Math.Min(corners[0].DotProduct(right), corners[1].DotProduct(right));
                    var u1 = Math.Max(corners[0].DotProduct(right), corners[1].DotProduct(right));
                    var v0 = Math.Min(corners[0].DotProduct(up), corners[1].DotProduct(up));
                    var v1 = Math.Max(corners[0].DotProduct(up), corners[1].DotProduct(up));
                    if (bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top || u1 <= u0 || v1 <= v0)
                        throw new InvalidOperationException("The view cannot be projected. Restore the elevation window and try again.");
                    if (level is not null)
                    {
                        var center = (corners[0] + corners[1]) * 0.5;
                        first = new XYZ(center.X, center.Y, level.ProjectElevation);
                    }
                    // A snapped 3D edge can be at another depth. Project only XY
                    // onto the view plane, preserving its exact chosen Z.
                    var normal = view.ViewDirection;
                    var horizontalNormal = new XYZ(normal.X, normal.Y, 0);
                    var depth = (first - view.Origin).DotProduct(normal) / horizontalNormal.DotProduct(normal);
                    first = new XYZ(first.X - horizontalNormal.X * depth, first.Y - horizontalNormal.Y * depth, first.Z);
                    var horizontalRight = new XYZ(normal.Y, -normal.X, 0).Normalize();
                    if (horizontalRight.DotProduct(right) < 0) horizontalRight = -horizontalRight;
                    var startScreen = new ScreenPosition(bounds.Left + (first.DotProduct(right) - u0) / (u1 - u0) * (bounds.Right - bounds.Left),
                        bounds.Bottom - (first.DotProduct(up) - v0) / (v1 - v0) * (bounds.Bottom - bounds.Top));
                    if (!bounds.Contains(startScreen)) throw new InvalidOperationException("The chosen elevation is outside the viewport. Zoom/pan to it and restart.");
                    var lineInput = new BomTrimLineWindow(bounds, startScreen, (u1 - u0) / (bounds.Right - bounds.Left),
                        document.Application.ShortCurveTolerance, level is null ? "First-point elevation (native snaps enabled)" : "Exact Level: " + level.Name);
                    _ = new WindowInteropHelper(lineInput) { Owner = application.MainWindowHandle };
                    if (lineInput.ShowDialog() != true) return Result.Cancelled;
                    var endpoint = BomTrimLineSpan.Endpoint(new(first.X * 304.8, first.Y * 304.8, first.Z * 304.8),
                        new(horizontalRight.X, horizontalRight.Y, 0), lineInput.SignedWidth * 304.8);
                    var second = new XYZ(endpoint.X / 304.8, endpoint.Y / 304.8, first.Z);
                    using (var preview = new Transaction(document, "Temporary BOM cut line"))
                    {
                        if (preview.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not show the cut-line preview.");
                        var failures = BomTrimFailures.Configure(preview);
                        var curve = document.Create.NewDetailCurve(view, Line.CreateBound(first, second));
                        view.SetElementOverrides(curve.Id, new OverrideGraphicSettings().SetProjectionLineColor(new Color(255, 80, 80)).SetProjectionLineWeight(6));
                        failures.Commit(preview);
                    }
                    ui.RefreshActiveView();
                    var side = new TaskDialog(title)
                    {
                        MainInstruction = "Which side of the red line should remain?",
                        MainContent = "STRAIGHT PIPES / DUCTS / CONDUITS ONLY across the project, including hidden straights—not just the visible line span. Fittings, accessories and all other objects are not cut, deleted or recolored. Outside-end fitting connectors may become open; geometry/type/parameters must stay unchanged. Repeat at the other boundary for the floor band. Unsafe straights are skipped individually.",
                        CommonButtons = TaskDialogCommonButtons.Cancel
                    };
                    side.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Keep ABOVE — remove below");
                    side.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Keep BELOW — remove above");
                    var choice = side.Show();
                    if (choice is not (TaskDialogResult.CommandLink1 or TaskDialogResult.CommandLink2)) return Result.Cancelled;
                    cut = new(first.Z, choice == TaskDialogResult.CommandLink1 ? BomTrimSide.Above : BomTrimSide.Below);
                    plan = BomTrimReader.Read(document, cut);
                    if (plan.Items.Count == 0) { TaskDialog.Show(title, "No affected straight pipe/duct/conduit candidates. Nothing will be changed."); return Result.Cancelled; }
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
            var changed = results.Any(r => r.Status is "Trimmed native run" or "Deleted outside");
            var skipped = results.Count(r => r.Status == "Skipped — unchanged");
            var resultSummary = (changed ? "Audited model changes committed. " : "No model elements were cut or deleted. ") +
                string.Join(" · ", results.GroupBy(r => r.Status).Select(g => $"{g.Key}: {g.Count():N0}")) +
                (skipped > 0 ? $"\n{skipped:N0} straights were skipped and left unchanged. Copy their IDs/reasons for review. Fittings/accessories are not removed or colored by this tool." : "");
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
    private sealed class LevelFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => element is Level;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
    private static string Summary(BomTrimCut cut, BomTrimSnapshot plan) =>
        $"STRAIGHTS ONLY · Keep {cut.Side.ToString().ToUpperInvariant()} · cut at internal Z {cut.Elevation * 304.8:0.###} mm (not a displayed shared/project elevation). " +
        $"Proposed: {plan.Items.Count(i => i.Action == BomTrimAction.TrimRun):N0} pipe/duct/conduit shortenings, " +
        $"{plan.Items.Count(i => i.Action == BomTrimAction.DeleteOutside):N0} outside deletions, {plan.Items.Count(i => i.Action == BomTrimAction.Review):N0} skipped/unchanged straights. " +
        $"{plan.Kept:N0} inside candidates untouched; {plan.Protected:N0} non-straight/protected runs excluded; fittings/accessories and all other categories are outside scope.";
}
