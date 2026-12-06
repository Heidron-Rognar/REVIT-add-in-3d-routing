using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class SystemFamilyCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        const string title = "SmoothRoute — System Families";
        try
        {
            var application = commandData.Application;
            var ui = application.ActiveUIDocument;
            if (ui is null || ui.Document.IsFamilyDocument)
            { TaskDialog.Show(title, "Open a Revit project first."); return Result.Cancelled; }
            if (ViewportRouteSession.Current is not null)
            { TaskDialog.Show(title, "Finish or cancel the active routing draft before inspecting/isolating a system. The draft has not been changed."); return Result.Cancelled; }
            if (ui.ActiveView is not View3D { IsTemplate: false, IsPerspective: false } view)
            { TaskDialog.Show(title, "Open an orthographic 3D view first (for example {3D}), then run System Families."); return Result.Cancelled; }
            var document = ui.Document;
            if (document.IsModifiable) throw new InvalidOperationException("Finish the current model edit before inspecting a system.");
            var selection = ui.Selection.GetElementIds();
            var seed = selection.Count == 1 ? document.GetElement(selection.First()) : null;
            if (seed is null || !SeedFilter.Supported(seed))
            {
                var reference = ui.Selection.PickObject(ObjectType.Element, new SeedFilter(),
                    "Pick a native pipe, duct, fitting, terminal or equipment on the desired piping/HVAC system. Esc cancels.");
                seed = document.GetElement(reference.ElementId);
            }
            var systems = SystemFamilyReader.SystemsFor(seed);
            if (systems.Count == 0)
            {
                TaskDialog.Show(title, SystemFamilyReader.Describe(seed) + "\n\nNo assigned native piping/HVAC system was found. " +
                    "A System Type alone is not an actual system membership. Unassigned elements, linked models, electrical circuits and conduit networks are not included in this tool.");
                return Result.Cancelled;
            }
            var chosen = systems[0];
            if (systems.Count > 1)
            {
                var choice = new SystemChoiceWindow(systems, SystemFamilyReader.Describe(seed));
                _ = new WindowInteropHelper(choice) { Owner = application.MainWindowHandle };
                if (choice.ShowDialog() != true || choice.SystemId is not { } id) return Result.Cancelled;
                chosen = systems.Single(s => s.Id == id);
            }
            var snapshot = SystemFamilyReader.Read(document, chosen.Id);
            var canModifyView = !document.IsReadOnly && view.CanUseTemporaryVisibilityModes();
            var window = new SystemFamilyWindow(chosen, SystemFamilyReader.Describe(seed), snapshot, canModifyView,
                canModifyView && view.IsTemporaryHideIsolateActive());
            _ = new WindowInteropHelper(window) { Owner = application.MainWindowHandle };
            if (window.ShowDialog() != true) return Result.Cancelled;
            if (!document.IsValidObject || !ui.Document.Equals(document) || ui.ActiveView.Id != view.Id)
                throw new InvalidOperationException("The active document/view changed. Run the tool again; no action was applied.");

            if (window.Action == SystemFamilyAction.ResetIsolation)
            {
                if (!view.IsTemporaryHideIsolateActive()) return Result.Succeeded;
                ChangeTemporaryMode(document, view, null); ui.RefreshActiveView(); return Result.Succeeded;
            }
            var ids = SystemFamilyInventory.SelectedIds(snapshot.Groups, window.CheckedTypeIds);
            // Re-read membership before applying. Never broaden to every instance of a
            // family/system TYPE, or silently act on a stale set from the modal window.
            var fresh = SystemFamilyReader.Read(document, chosen.Id);
            var current = SystemFamilyInventory.SelectedIds(fresh.Groups, window.CheckedTypeIds);
            if (ids.Count == 0 || !ids.SequenceEqual(current))
                throw new InvalidOperationException("The checked system membership/types changed or no elements were checked. Run the tool again; no selection/isolation was applied.");
            var elementIds = ids.Select(id => new ElementId(id)).ToList();
            if (window.Action == SystemFamilyAction.Highlight)
            {
                // Native Revit selection highlight, not persistent color overrides.
                ui.Selection.SetElementIds(elementIds); ui.RefreshActiveView(); return Result.Succeeded;
            }
            if (window.Action != SystemFamilyAction.Isolate) return Result.Cancelled;
            if (view.IsTemporaryHideIsolateActive())
            {
                var confirm = new TaskDialog(title)
                {
                    MainInstruction = "Replace this view's existing temporary hide/isolate?",
                    MainContent = "This will replace the current temporary hide/isolate set with the checked members of " + chosen.Display +
                        ". It does not modify permanent category/view filters, section boxes or element parameters. Cancel leaves the current temporary set unchanged.",
                    CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
                    DefaultButton = TaskDialogResult.Cancel
                };
                if (confirm.Show() != TaskDialogResult.Ok) return Result.Cancelled;
            }
            ChangeTemporaryMode(document, view, elementIds);
            ui.RefreshActiveView();
            return Result.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        catch (Exception ex)
        {
            message = "System Families action failed: " + ex.Message;
            return Result.Failed;
        }
    }

    private static void ChangeTemporaryMode(Document document, View3D view, ICollection<ElementId>? ids)
    {
        if (document.IsReadOnly || !view.CanUseTemporaryVisibilityModes())
            throw new InvalidOperationException("This view/document does not allow temporary visibility changes. Highlight/count instead.");
        using var transaction = new Transaction(document, ids is null ? "SmoothRoute — Reset temporary isolation" : "SmoothRoute — Isolate system families");
        if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start a temporary-view transaction.");
        if (view.IsTemporaryHideIsolateActive()) view.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
        if (ids is not null) view.IsolateElementsTemporary(ids);
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Revit did not commit the temporary visibility change.");
    }
    private sealed class SeedFilter : ISelectionFilter
    {
        public static bool Supported(Element element) => element is MEPCurve or FamilyInstance or MEPSystem;
        public bool AllowElement(Element element) => Supported(element);
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
