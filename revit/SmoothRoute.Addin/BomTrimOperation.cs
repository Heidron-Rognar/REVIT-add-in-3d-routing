using Autodesk.Revit.DB;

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
        using var all = new TransactionGroup(document, "SmoothRoute — Straight-only floor BOM trim");
        if (all.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start the cut safety group.");
        try
        {
            var results = new List<BomTrimResultRow>();
            foreach (var item in plan.Items)
            {
                if (item.Action == BomTrimAction.Review)
                { results.Add(Row(item, "Skipped — unchanged", item.Reason)); continue; }
                // Commit/audit/rollback ONE straight at a time. Unsafe dependencies
                // cannot cancel other independently verified runs or slip through.
                results.Add(ApplyOne(document, view, cut, item));
            }
            if (all.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException("Could not finalize the straight-only cut.");
            return results;
        }
        finally
        {
            if (all.GetStatus() == TransactionStatus.Started && all.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not verify full rollback. Do not save; reopen the saved BOM copy.");
        }
    }
    private static BomTrimResultRow ApplyOne(Document document, View view, BomTrimCut cut, BomTrimItem item)
    {
        using var group = new TransactionGroup(document, "SmoothRoute — Verify one straight");
        if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not isolate a straight-run safety check.");
        var audit = new BomTrimAudit(document, view);
        document.Application.DocumentChanged += audit.Changed;
        try
        {
            var element = document.GetElement(new ElementId(item.Id));
            if (element is not MEPCurve curve || BomTrimReader.Protected(element)) throw new InvalidOperationException("No longer a supported native straight run.");
            if (BomTrimReader.EditBlock(element) is { } blocked) throw new InvalidOperationException(blocked);
            audit.TrackNeighbors(new(new[] { item }, 0, 0));
            string reason;
            using (var transaction = new Transaction(document, BomTrimAudit.TransactionName))
            {
                if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start a straight-run edit.");
                var failures = BomTrimFailures.Configure(transaction);
                if (item.Action == BomTrimAction.TrimRun)
                {
                    Trim(document, curve, cut, audit);
                    audit.AllowedModified.Add(item.Id);
                    reason = "Shortened the original native run at the plane. Discarded-end fitting ports may now be open; no fitting moved or deleted, no cap added.";
                }
                else
                {
                    foreach (var port in curve.ConnectorManager.Connectors.Cast<Connector>().ToArray()) Disconnect(port, audit);
                    document.Regenerate();
                    var deleted = document.Delete(curve.Id).Select(id => id.Value).ToArray();
                    if (!BomTrimSafety.AllowsDeletion(deleted, new[] { item.Id }) || !deleted.Contains(item.Id))
                        throw new InvalidOperationException("Deletion would remove something other than this straight (possibly tags, insulation or another dependent element).");
                    audit.AllowedDeleted.Add(item.Id);
                    reason = "Deleted only this outside straight. Its former fitting/neighbor ports may now be open; no fitting or accessory was deleted.";
                }
                document.Regenerate(); audit.RequiresObservation = true;
                failures.Commit(transaction);
            }
            audit.Validate();
            if (group.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException("Could not finalize this straight-run check.");
            return Row(item, item.Action == BomTrimAction.TrimRun ? "Trimmed native run" : "Deleted outside", reason);
        }
        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            if (group.GetStatus() != TransactionStatus.Started || group.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not verify per-straight rollback; aborting the complete operation.", ex);
            return Row(item, "Skipped — unchanged", ex.Message);
        }
        finally
        {
            document.Application.DocumentChanged -= audit.Changed;
            if (group.GetStatus() == TransactionStatus.Started && group.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not restore a straight-run check. Do not save; reopen the BOM copy.");
        }
    }
    private static void Trim(Document document, MEPCurve run, BomTrimCut cut, BomTrimAudit audit)
    {
        if (!BomTrimReader.CanTrim(run, cut, document.Application.ShortCurveTolerance * 1.01, out var reason)) throw new InvalidOperationException(reason);
        var location = (LocationCurve)run.Location; var line = (Line)location.Curve;
        if (!cut.TrySplit(line.GetEndPoint(0).Z, line.GetEndPoint(1).Z, line.Length, document.Application.ShortCurveTolerance * 1.01, out var fraction, out var keepStart))
            throw new InvalidOperationException("The straight no longer crosses the cut safely.");
        var point = line.Evaluate(fraction, true);
        var keptEnd = line.GetEndPoint(keepStart ? 0 : 1); var removedEnd = line.GetEndPoint(keepStart ? 1 : 0);
        var expectedLength = line.Length * (keepStart ? fraction : 1 - fraction);
        var oldType = run.GetTypeId(); var oldLevel = run.LevelId;
        var profile = Profiles(run); var keptConnections = ConnectionsAt(run, keptEnd);
        var outsidePort = run.ConnectorManager.Connectors.Cast<Connector>().Single(c => c.Origin.DistanceTo(removedEnd) < 1e-6);
        Disconnect(outsidePort, audit); // never drag a fitting to the new cut end
        document.Regenerate();
        // No BreakCurve / new run / clone: native LocationCurve shortening also
        // supports straight Conduit, for which Revit has no BreakCurve API.
        location.Curve = keepStart ? Line.CreateBound(keptEnd, point) : Line.CreateBound(point, keptEnd);
        document.Regenerate();
        if (run.Location is not LocationCurve { Curve: Line actual } || run.GetTypeId() != oldType || run.LevelId != oldLevel ||
            Math.Abs(actual.Length - expectedLength) > 1e-6 || !HasEnd(actual, point) || !HasEnd(actual, keptEnd) ||
            profile != Profiles(run) || !keptConnections.SequenceEqual(ConnectionsAt(run, keptEnd)))
            throw new InvalidOperationException("Shortening changed the expected native type, level, profile, retained geometry or retained-end connections.");
        var end = run.ConnectorManager.Connectors.Cast<Connector>().Single(c => c.Origin.DistanceTo(point) < 1e-6);
        if (end.IsConnected) throw new InvalidOperationException("The new boundary end unexpectedly reconnected; no automatic fitting or connection is permitted.");
    }
    private static void Disconnect(Connector port, BomTrimAudit audit)
    {
        foreach (var other in port.AllRefs.Cast<Connector>().ToArray())
        {
            if (other.Owner.Id == port.Owner.Id || other.ConnectorType == ConnectorType.Logical || !port.IsConnectedTo(other)) continue;
            audit.ExpectDisconnection(port, other);
            port.DisconnectFrom(other);
        }
    }
    private static string Profiles(MEPCurve curve)
    {
        string Size(Connector c) => c.Shape switch
        {
            ConnectorProfileType.Round => FormattableString.Invariant($"R:{c.Radius:R}"),
            ConnectorProfileType.Rectangular or ConnectorProfileType.Oval => FormattableString.Invariant($"{c.Shape}:{c.Width:R}:{c.Height:R}"),
            _ => throw new InvalidOperationException("Unsupported straight-run connector profile.")
        };
        var ports = curve.ConnectorManager.Connectors.Cast<Connector>().ToArray();
        if (ports.Length != 2 || ports.Any(c => c.ConnectorType != ConnectorType.End)) throw new InvalidOperationException("The straight must have exactly two end connectors.");
        return string.Join(";", ports.Select(Size).OrderBy(s => s, StringComparer.Ordinal));
    }
    private static bool HasEnd(Line line, XYZ point) => line.GetEndPoint(0).DistanceTo(point) < 1e-6 || line.GetEndPoint(1).DistanceTo(point) < 1e-6;
    private static long[] ConnectionsAt(MEPCurve curve, XYZ point) => curve.ConnectorManager.Connectors.Cast<Connector>()
        .Single(c => c.ConnectorType == ConnectorType.End && c.Origin.DistanceTo(point) < 1e-6).AllRefs.Cast<Connector>()
        .Where(c => c.Owner.Id != curve.Id && c.ConnectorType != ConnectorType.Logical).Select(c => c.Owner.Id.Value).Distinct().OrderBy(id => id).ToArray();
    private static BomTrimResultRow Row(BomTrimItem item, string status, string reason) => new(item.Id, item.Category, item.Name, status, reason);
}
