using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

internal sealed class BomTrimFailures : IFailuresPreprocessor
{
    public List<string> Messages { get; } = new();
    public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
    {
        foreach (var failure in accessor.GetFailureMessages()) Messages.Add(failure.GetDescriptionText());
        // Never suppress warnings or leave a modeless Pending commit. Any failure
        // rolls back the whole operation, not just the last item's edit.
        return Messages.Count > 0 ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
    }
    public static BomTrimFailures Configure(Transaction transaction)
    {
        var failures = new BomTrimFailures();
        transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
            .SetFailuresPreprocessor(failures).SetClearAfterRollback(true).SetForcedModalHandling(true));
        return failures;
    }
    public void Commit(Transaction transaction)
    {
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Revit rolled back the operation. " + string.Join("; ", Messages));
    }
}

internal static class BomTrimOperation
{
    public static IReadOnlyList<BomTrimResultRow> Apply(Document document, View view, BomTrimCut cut, BomTrimSnapshot plan)
    {
        using var group = new TransactionGroup(document, "SmoothRoute — Floor BOM Trim (audited)");
        if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start the cut safety group.");
        var audit = new BomTrimAudit(document, view);
        document.Application.DocumentChanged += audit.Changed;
        try
        {
            var rows = ApplyTransaction(document, view, cut, plan, audit);
            audit.Validate();
            if (group.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException("Could not finalize the audited cut.");
            return rows;
        }
        finally
        {
            document.Application.DocumentChanged -= audit.Changed;
            if (group.GetStatus() == TransactionStatus.Started && group.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not verify full rollback. Do not save this project; close it and reopen the saved BOM copy.");
        }
    }
    private static IReadOnlyList<BomTrimResultRow> ApplyTransaction(Document document, View view, BomTrimCut cut, BomTrimSnapshot plan, BomTrimAudit audit)
    {
        var results = new Dictionary<long, BomTrimResultRow>(); var review = new Dictionary<long, string>();
        var outside = plan.Items.Where(i => i.Action == BomTrimAction.DeleteOutside).Select(i => i.Id).ToHashSet();
        var removed = new HashSet<long>();
        using var transaction = new Transaction(document, BomTrimAudit.TransactionName);
        if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start the BOM cut transaction.");
        var failures = BomTrimFailures.Configure(transaction);
        // Split first, before any original outside runs are removed, to validate
        // connectivity at the retained endpoint against the original live network.
        foreach (var item in plan.Items.OrderBy(i => i.Action == BomTrimAction.TrimRun ? 0 : 1))
        {
            if (removed.Contains(item.Id)) { results[item.Id] = Result(item, "Deleted outside", "Removed as an approved outside dependency."); continue; }
            if (item.Action == BomTrimAction.Review) { review[item.Id] = item.Reason; continue; }
            using var sub = new SubTransaction(document);
            if (sub.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start the per-element safety check.");
            try
            {
                var element = document.GetElement(new ElementId(item.Id)) ?? throw new InvalidOperationException("Element no longer exists.");
                if (BomTrimReader.Protected(element) || BomTrimReader.EditBlock(element) is { }) throw new InvalidOperationException("Element is now protected or not editable in this scope.");
                List<long> deleted;
                ElementId? addedId = null;
                string status;
                string reason;
                if (item.Action == BomTrimAction.TrimRun)
                {
                    var retained = Split(document, (MEPCurve)element, cut, outside, out deleted, out addedId);
                    status = "Trimmed native run"; reason = $"Retained element ID {retained.Value}; open end at cut. No cap created.";
                }
                else
                {
                    deleted = document.Delete(element.Id).Select(id => id.Value).ToList();
                    if (!BomTrimSafety.AllowsDeletion(deleted, outside))
                        throw new InvalidOperationException("Deletion would also remove retained/unsupported elements, annotations or unknown dependencies.");
                    status = "Deleted outside"; reason = "Only independently approved outside element IDs were removed.";
                }
                document.Regenerate();
                if (sub.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Per-element safety check did not commit.");
                removed.UnionWith(deleted); audit.AllowedDeleted.UnionWith(deleted);
                if (addedId is not null) audit.AllowedAdded.Add(addedId.Value);
                if (item.Action == BomTrimAction.TrimRun) audit.AllowedModified.Add(item.Id);
                results[item.Id] = Result(item, status, reason);
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; } // document must not be read after a regeneration failure
            catch (Exception ex)
            {
                if (sub.GetStatus() == TransactionStatus.Started && sub.RollBack() != TransactionStatus.RolledBack)
                    throw new InvalidOperationException("Could not roll back an individual safety check; aborting the whole operation.", ex);
                outside.Remove(item.Id); // a rejected deletion may not be consumed by a later cascade
                review[item.Id] = "Not changed: " + ex.Message;
            }
        }
        using var fills = new FilteredElementCollector(document);
        var solid = fills.OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
            .FirstOrDefault(f => f.GetFillPattern().IsSolidFill && f.GetFillPattern().Target == FillPatternTarget.Drafting)?.Id;
        foreach (var item in plan.Items.Where(i => review.ContainsKey(i.Id)))
        {
            var element = document.GetElement(new ElementId(item.Id));
            if (element is null) throw new InvalidOperationException("An unapproved review element was removed; the whole operation has been rolled back.");
            using var sub = new SubTransaction(document);
            if (sub.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start the yellow-review override.");
            try
            {
                var yellow = new Color(255, 255, 0);
                var graphics = view.GetElementOverrides(element.Id);
                graphics.SetProjectionLineColor(yellow).SetCutLineColor(yellow).SetHalftone(false);
                if (solid is not null)
                    graphics.SetSurfaceForegroundPatternId(solid).SetSurfaceForegroundPatternColor(yellow).SetSurfaceForegroundPatternVisible(true)
                        .SetCutForegroundPatternId(solid).SetCutForegroundPatternColor(yellow).SetCutForegroundPatternVisible(true);
                view.SetElementOverrides(element.Id, graphics);
                if (sub.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Yellow override was not committed.");
                results[item.Id] = Result(item, "Left intact — YELLOW", review[item.Id]);
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Exception ex)
            {
                if (sub.GetStatus() == TransactionStatus.Started && sub.RollBack() != TransactionStatus.RolledBack)
                    throw new InvalidOperationException("Could not roll back an individual safety check; aborting the whole operation.", ex);
                results[item.Id] = Result(item, "Left intact — UNMARKED", review[item.Id] + " Yellow override unavailable: " + ex.Message);
            }
        }
        failures.Commit(transaction);
        return plan.Items.Select(i => results[i.Id]).ToArray();
    }

    private static ElementId Split(Document document, MEPCurve original, BomTrimCut cut, HashSet<long> outside, out List<long> deleted, out ElementId? addedId)
    {
        var minimum = document.Application.ShortCurveTolerance * 1.01;
        if (!BomTrimReader.CanSplit(original, cut, minimum, out var reason)) throw new InvalidOperationException(reason);
        var line = (Line)((LocationCurve)original.Location).Curve;
        if (!cut.TrySplit(line.GetEndPoint(0).Z, line.GetEndPoint(1).Z, line.Length, minimum, out var fraction, out var keepStart))
            throw new InvalidOperationException("The run no longer crosses the cut safely.");
        var expectedLength = line.Length * (keepStart ? fraction : 1 - fraction);
        var point = line.Evaluate(fraction, true);
        var keptEnd = line.GetEndPoint(keepStart ? 0 : 1);
        var oldType = original.GetTypeId();
        var neighbors = ConnectionsAt(original, keptEnd);
        var newId = original is Pipe ? PlumbingUtils.BreakCurve(document, original.Id, point) : MechanicalUtils.BreakCurve(document, original.Id, point);
        addedId = newId;
        if (newId == ElementId.InvalidElementId) throw new InvalidOperationException("Revit rejected the native split.");
        document.Regenerate();
        var pieces = new[] { document.GetElement(original.Id) as MEPCurve, document.GetElement(newId) as MEPCurve };
        if (pieces.Any(p => p is null)) throw new InvalidOperationException("Split did not produce two native runs.");
        var kept = pieces.Single(p => MidDistance(p!, cut) > 0)!;
        var discarded = pieces.Single(p => p!.Id != kept.Id)!;
        var keptLine = (Line)((LocationCurve)kept.Location).Curve;
        if (kept.GetTypeId() != oldType || discarded.GetTypeId() != oldType ||
            Math.Abs(keptLine.Length - expectedLength) > 1e-6 ||
            !HasEnd(keptLine, point) || !HasEnd(keptLine, keptEnd) ||
            !ConnectionsAt(kept, keptEnd).SequenceEqual(neighbors))
            throw new InvalidOperationException("Split changed the expected native type, retained geometry or retained-end connectivity.");
        var discardedId = discarded.Id;
        deleted = document.Delete(discardedId).Select(id => id.Value).ToList();
        if (!BomTrimSafety.AllowsDeletion(deleted, outside, discardedId.Value) || deleted.Contains(kept.Id.Value))
            throw new InvalidOperationException("Discarding the cut piece would delete retained/unsupported elements, annotations or unknown dependencies.");
        document.Regenerate();
        if (!kept.IsValidObject || !ConnectionsAt(kept, keptEnd).SequenceEqual(neighbors))
            throw new InvalidOperationException("Discarding the outside piece changed retained-end connectivity.");
        return kept.Id;
    }
    private static bool HasEnd(Line line, XYZ point) => line.GetEndPoint(0).DistanceTo(point) < 1e-6 || line.GetEndPoint(1).DistanceTo(point) < 1e-6;
    private static double MidDistance(MEPCurve curve, BomTrimCut cut) => cut.SignedDistance(((LocationCurve)curve.Location).Curve.Evaluate(0.5, true).Z);
    private static long[] ConnectionsAt(MEPCurve curve, XYZ point)
    {
        var connector = curve.ConnectorManager.Connectors.Cast<Connector>().Single(c => c.ConnectorType == ConnectorType.End && c.Origin.DistanceTo(point) < 1e-6);
        return connector.AllRefs.Cast<Connector>().Where(c => c.Owner.Id != curve.Id && c.ConnectorType == ConnectorType.End)
            .Select(c => c.Owner.Id.Value).Distinct().OrderBy(id => id).ToArray();
    }
    private static BomTrimResultRow Result(BomTrimItem item, string status, string reason) => new(item.Id, item.Category, item.Name, status, reason);
}
