using Autodesk.Revit.DB;

namespace SmoothRoute;

internal static class BomTrimReviewGraphics
{
    // Optional graphics are isolated AFTER a successful geometry audit. If Revit
    // creates opaque view bookkeeping we cannot prove safe, roll back THIS pass,
    // keep the verified cut, and honestly report every review item as UNMARKED.
    // A regeneration failure or unverifiable rollback still aborts the whole cut.
    public static IReadOnlyList<BomTrimResultRow> Apply(Document document, View view, BomTrimSnapshot plan,
        Dictionary<long, BomTrimResultRow> modelResults, Dictionary<long, string> review)
    {
        if (review.Count == 0) return plan.Items.Select(i => modelResults[i.Id]).ToArray();
        var rows = new Dictionary<long, BomTrimResultRow>(modelResults);
        using var group = new TransactionGroup(document, "SmoothRoute — optional yellow review (audited)");
        if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not isolate yellow-review graphics.");
        var audit = new BomTrimAudit(document, view, graphicsOnly: true);
        document.Application.DocumentChanged += audit.Changed;
        try
        {
            foreach (var item in plan.Items.Where(i => review.ContainsKey(i.Id)))
            {
                var element = document.GetElement(new ElementId(item.Id)) ?? throw new InvalidOperationException("A review element is missing before coloring.");
                audit.TrackUnchanged(element);
            }
            using (var transaction = new Transaction(document, BomTrimAudit.GraphicsTransactionName))
            {
                if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start the yellow-review transaction.");
                var failures = BomTrimFailures.Configure(transaction);
                using var fills = new FilteredElementCollector(document);
                var solid = fills.OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                    .FirstOrDefault(f => f.GetFillPattern().IsSolidFill && f.GetFillPattern().Target == FillPatternTarget.Drafting)?.Id;
                foreach (var item in plan.Items.Where(i => review.ContainsKey(i.Id)))
                {
                    using var sub = new SubTransaction(document);
                    if (sub.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start a review override.");
                    try
                    {
                        var element = document.GetElement(new ElementId(item.Id)) ?? throw new InvalidOperationException("Review element no longer exists.");
                        if (BomTrimReader.Protected(element)) throw new InvalidOperationException("Review element is outside the MEP scope.");
                        var yellow = new Color(255, 255, 0);
                        var graphics = view.GetElementOverrides(element.Id);
                        graphics.SetProjectionLineColor(yellow).SetCutLineColor(yellow).SetHalftone(false);
                        if (solid is not null)
                            graphics.SetSurfaceForegroundPatternId(solid).SetSurfaceForegroundPatternColor(yellow).SetSurfaceForegroundPatternVisible(true)
                                .SetCutForegroundPatternId(solid).SetCutForegroundPatternColor(yellow).SetCutForegroundPatternVisible(true);
                        view.SetElementOverrides(element.Id, graphics);
                        if (sub.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Yellow override did not commit.");
                        audit.RequiresObservation = true;
                        rows[item.Id] = new(item.Id, item.Category, item.Name, "Left intact — YELLOW", review[item.Id]);
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception ex)
                    {
                        if (sub.GetStatus() == TransactionStatus.Started && sub.RollBack() != TransactionStatus.RolledBack)
                            throw new InvalidOperationException("Could not verify review-override rollback.", ex);
                        rows[item.Id] = new(item.Id, item.Category, item.Name, "Left intact — UNMARKED", review[item.Id] + " Yellow unavailable: " + ex.Message);
                    }
                }
                failures.Commit(transaction);
            }
            audit.Validate();
            if (group.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException("Could not finalize review graphics.");
            return plan.Items.Select(i => rows[i.Id]).ToArray();
        }
        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
        catch (Exception ex)
        {
            if (group.GetStatus() != TransactionStatus.Started || group.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not verify yellow-pass rollback; the complete cut must be aborted.", ex);
            System.Diagnostics.Trace.TraceWarning("SmoothRoute yellow-only pass rolled back; verified model cut retained: " + ex);
            return plan.Items.Select(item => review.ContainsKey(item.Id)
                ? new BomTrimResultRow(item.Id, item.Category, item.Name, "Left intact — UNMARKED",
                    review[item.Id] + " Model pass passed its audit; yellow-only pass was rolled back: " + ex.Message)
                : modelResults[item.Id]).ToArray();
        }
        finally
        {
            document.Application.DocumentChanged -= audit.Changed;
            if (group.GetStatus() == TransactionStatus.Started && group.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not restore the isolated yellow pass. Do not save; reopen the BOM copy.");
        }
    }
}
