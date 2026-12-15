using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Electrical;

namespace SmoothRoute;

internal sealed class BomTrimFailures : IFailuresPreprocessor
{
    public List<string> Messages { get; } = new();
    public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
    {
        foreach (var failure in accessor.GetFailureMessages()) Messages.Add(failure.GetDescriptionText());
        // Never suppress warnings or leave a modeless Pending commit. Any failure
        // rolls back this native transaction; the enclosing per-run check reports a skip.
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
    private sealed record Peer(long Owner, int Port, BomTrimLink Before);
    private sealed record GapResult(ElementId First, ElementId Second, ElementId Type, ElementId Level, ElementId SystemType,
        string Profile, string OuterFrameA, string OuterFrameB, XYZ A, XYZ B, XYZ GapA, XYZ GapB, double OriginalLength, Peer[] AtA, Peer[] AtB);

    public static IReadOnlyList<BomTrimResultRow> Apply(Document document, BomCutViewScope scope, BomTrimSnapshot plan)
    {
        scope.Stroke.Validate();
        using var all = new TransactionGroup(document, "SmoothRoute — Split straights with 1 mm gap (keep both)");
        if (all.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start gap safety group.");
        try
        {
            var results = new List<BomTrimResultRow>();
            foreach (var item in plan.Items)
                results.Add(item.Action == BomTrimAction.Skip ? Row(item, "Skipped — unchanged", item.Reason) : ApplyOne(document, scope, item));
            if (all.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException("Could not finalize split-with-gap.");
            return results;
        }
        finally
        {
            if (all.GetStatus() == TransactionStatus.Started && all.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not verify full rollback. Do not save; reopen the saved BOM copy.");
        }
    }
    private static BomTrimResultRow ApplyOne(Document document, BomCutViewScope scope, BomTrimItem item)
    {
        using var group = new TransactionGroup(document, "SmoothRoute — Verify one gap split");
        if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not isolate a gap-split check.");
        var audit = new BomTrimAudit(document, scope.View);
        document.Application.DocumentChanged += audit.Changed;
        try
        {
            var element = document.GetElement(new ElementId(item.Id));
            if (element is not MEPCurve run || BomTrimReader.Protected(element)) throw new InvalidOperationException("No longer a supported native straight.");
            var current = BomTrimReader.Candidate(document, scope, element);
            if (current is null) throw new InvalidOperationException("Run no longer crosses the visible finite stroke; unchanged.");
            if (current.Action != BomTrimAction.SplitWithGap) throw new InvalidOperationException(current.Reason);
            audit.TrackNeighbors(new(new[] { item }));
            audit.CaptureRunAuxiliaries(run); // before native edits; no guessed generic-Element whitelist
            GapResult result;
            using (var transaction = new Transaction(document, BomTrimAudit.TransactionName))
            {
                if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("Could not start split-with-gap.");
                var failures = BomTrimFailures.Configure(transaction);
                result = Split(document, run, scope, audit);
                ValidateResult(document, result); // verify before AND after commit/updaters
                audit.RequiresObservation = true;
                failures.Commit(transaction);
            }
            ValidateResult(document, result);
            audit.Validate();
            if (group.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException("Could not finalize this gap split.");
            return new(item.Id, item.Category, item.Name, "Split with 1 mm gap", $"Both pieces kept: IDs {result.First.Value} and {result.Second.Value}. Gap is 1 mm along the centerline, centered at the drawn stroke intersection; both gap ends open. No outside-side deletion." + audit.AuxiliarySummary, result.First.Value == item.Id ? result.Second.Value : result.First.Value);
        }
        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            if (group.GetStatus() != TransactionStatus.Started || group.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not verify per-run rollback; aborting the complete operation.", ex);
            return Row(item, "Skipped — unchanged", ex.Message);
        }
        finally
        {
            document.Application.DocumentChanged -= audit.Changed;
            if (group.GetStatus() == TransactionStatus.Started && group.RollBack() != TransactionStatus.RolledBack)
                throw new InvalidOperationException("Could not restore a gap-split check. Do not save; reopen the BOM copy.");
        }
    }
    private static GapResult Split(Document document, MEPCurve run, BomCutViewScope scope, BomTrimAudit audit)
    {
        var line = (Line)((LocationCurve)run.Location).Curve;
        if (!scope.Crosses(run, line, out var centerFraction)) throw new InvalidOperationException("Run no longer intersects the finite cut stroke in the active view.");
        var plan = BomGapGeometry.PlanAtFraction(centerFraction, BomGapCut.GapFeet, line.Length, document.Application.ShortCurveTolerance * 1.01);
        if (plan.Decision != BomGapDecision.Split) throw new InvalidOperationException(plan.Reason);
        var a = line.GetEndPoint(0); var b = line.GetEndPoint(1);
        var gapA = line.Evaluate(plan.FirstFraction, true); var gapB = line.Evaluate(plan.SecondFraction, true);
        var center = line.Evaluate(centerFraction, true);
        var originalLength = line.Length; var oldType = run.GetTypeId(); var oldLevel = run.LevelId;
        var oldSystem = SystemType(run); var profile = Profiles(run);
        var outerFrameA = BomTrimStateReader.Port(EndAt(run, a)); var outerFrameB = BomTrimStateReader.Port(EndAt(run, b));
        var atA = CapturePeers(EndAt(run, a), audit); var atB = CapturePeers(EndAt(run, b), audit);
        MEPCurve first, second;
        if (run is Conduit)
        {
            // Revit has no native conduit BreakCurve. Copy one curve, retain native
            // instance metadata, then hand off ONLY the original far outer port.
            var ids = ElementTransformUtils.CopyElement(document, run.Id, XYZ.Zero);
            if (ids.Count != 1 || document.GetElement(ids.Single()) is not Conduit copy)
                throw new InvalidOperationException("Conduit copy introduced dependent objects or did not produce one native conduit.");
            document.Regenerate();
            if (Ends(copy).Any(c => c.IsConnected)) throw new InvalidOperationException("Copied conduit unexpectedly acquired connections.");
            foreach (var peer in atB) EndAt(run, b).DisconnectFrom(FindPeer(document, peer));
            document.Regenerate();
            ((LocationCurve)run.Location).Curve = Line.CreateBound(a, gapA);
            ((LocationCurve)copy.Location).Curve = Line.CreateBound(gapB, b);
            document.Regenerate();
            foreach (var peer in atB) { EndAt(copy, b).ConnectTo(FindPeer(document, peer)); document.Regenerate(); }
            first = run; second = copy;
        }
        else
        {
            var originalId = run.Id;
            var newId = run is Pipe ? PlumbingUtils.BreakCurve(document, originalId, center) : MechanicalUtils.BreakCurve(document, originalId, center);
            if (newId == ElementId.InvalidElementId) throw new InvalidOperationException("Revit rejected the native straight split.");
            document.Regenerate();
            var pieces = new[] { Resolve(document, originalId), Resolve(document, newId) };
            first = pieces.Single(p => HasEnd((Line)((LocationCurve)p.Location).Curve, a));
            second = pieces.Single(p => HasEnd((Line)((LocationCurve)p.Location).Curve, b));
            if (first.Id == second.Id) throw new InvalidOperationException("Split did not preserve both outer pieces.");
            var innerA = EndAt(first, center); var innerB = EndAt(second, center);
            if (innerA.IsConnectedTo(innerB)) innerA.DisconnectFrom(innerB);
            if (innerA.IsConnected || innerB.IsConnected) throw new InvalidOperationException("Native split unexpectedly created an inner fitting/connection.");
            ((LocationCurve)first.Location).Curve = Line.CreateBound(a, gapA);
            ((LocationCurve)second.Location).Curve = Line.CreateBound(gapB, b);
            document.Regenerate();
        }
        if (first.Id != run.Id && second.Id != run.Id) throw new InvalidOperationException("Original straight identity was lost.");
        var added = first.Id == run.Id ? second.Id : first.Id;
        audit.AllowedModified.Add(run.Id.Value); audit.AllowedAdded.Add(added.Value);
        foreach (var peer in atA) audit.ExpectReplacement(peer.Owner, peer.Before, first.Id.Value);
        foreach (var peer in atB) audit.ExpectReplacement(peer.Owner, peer.Before, second.Id.Value);
        return new(first.Id, second.Id, oldType, oldLevel, oldSystem, profile, outerFrameA, outerFrameB, a, b, gapA, gapB, originalLength, atA, atB);
    }
    private static void ValidateResult(Document document, GapResult result)
    {
        var first = Resolve(document, result.First); var second = Resolve(document, result.Second);
        var a = (Line)((LocationCurve)first.Location).Curve; var b = (Line)((LocationCurve)second.Location).Curve;
        foreach (var piece in new[] { first, second })
            if (piece.GetTypeId() != result.Type || piece.LevelId != result.Level || SystemType(piece) != result.SystemType || Profiles(piece) != result.Profile)
                throw new InvalidOperationException("Split changed native type, level, system type or profile.");
        if (!HasEnd(a, result.A) || !HasEnd(a, result.GapA) || !HasEnd(b, result.GapB) || !HasEnd(b, result.B) ||
            Math.Abs(a.Length - result.A.DistanceTo(result.GapA)) > 1e-7 || Math.Abs(b.Length - result.GapB.DistanceTo(result.B)) > 1e-7 ||
            Math.Abs(a.Length + b.Length + BomGapCut.GapFeet - result.OriginalLength) > 1e-7 ||
            Math.Abs(EndAt(first, result.GapA).Origin.DistanceTo(EndAt(second, result.GapB).Origin) - BomGapCut.GapFeet) > 1e-7)
            throw new InvalidOperationException("The two retained lengths/endpoints do not form the requested exact 1 mm gap.");
        if (BomTrimStateReader.Port(EndAt(first, result.A)) != result.OuterFrameA || BomTrimStateReader.Port(EndAt(second, result.B)) != result.OuterFrameB)
            throw new InvalidOperationException("An original outer connector's position, direction or profile frame changed.");
        if (EndAt(first, result.GapA).IsConnected || EndAt(second, result.GapB).IsConnected)
            throw new InvalidOperationException("Gap ends reconnected; the requested open gap was not preserved.");
        if (!PeerIds(EndAt(first, result.A)).SequenceEqual(result.AtA.Select(p => (p.Owner, p.Port)).OrderBy(p => p.Owner).ThenBy(p => p.Port)) ||
            !PeerIds(EndAt(second, result.B)).SequenceEqual(result.AtB.Select(p => (p.Owner, p.Port)).OrderBy(p => p.Owner).ThenBy(p => p.Port)))
            throw new InvalidOperationException("An original outer-end connection changed.");
    }
    private static Peer[] CapturePeers(Connector end, BomTrimAudit audit) => end.AllRefs.Cast<Connector>()
        .Where(c => c.Owner.Id != end.Owner.Id && c.ConnectorType != ConnectorType.Logical && end.IsConnectedTo(c))
        .Select(c => new Peer(c.Owner.Id.Value, c.Id, audit.CaptureConnection(end, c))).ToArray();
    private static (long Owner, int Port)[] PeerIds(Connector end) => end.AllRefs.Cast<Connector>()
        .Where(c => c.Owner.Id != end.Owner.Id && c.ConnectorType != ConnectorType.Logical && end.IsConnectedTo(c))
        .Select(c => (Owner: c.Owner.Id.Value, Port: c.Id)).OrderBy(p => p.Owner).ThenBy(p => p.Port).ToArray();
    private static Connector FindPeer(Document document, Peer peer)
    {
        var owner = document.GetElement(new ElementId(peer.Owner));
        var manager = owner is MEPCurve curve ? curve.ConnectorManager : (owner as FamilyInstance)?.MEPModel?.ConnectorManager;
        return manager?.Lookup(peer.Port) ?? throw new InvalidOperationException("An original neighbor connector was lost.");
    }
    private static ElementId SystemType(MEPCurve run) => run is Pipe
        ? run.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId
        : run is Duct ? run.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId : ElementId.InvalidElementId;
    private static MEPCurve Resolve(Document document, ElementId id) => document.GetElement(id) is MEPCurve curve && BomTrimReader.IsStraightRun(curve)
        ? curve : throw new InvalidOperationException("A retained native straight is missing or no longer straight.");
    private static List<Connector> Ends(MEPCurve run)
    {
        var ports = run.ConnectorManager.Connectors.Cast<Connector>().ToList();
        if (ports.Count != 2 || ports.Any(c => c.ConnectorType != ConnectorType.End)) throw new InvalidOperationException("Expected exactly two native end connectors.");
        return ports;
    }
    private static Connector EndAt(MEPCurve run, XYZ point) => Ends(run).Single(c => c.Origin.DistanceTo(point) < 1e-6);
    private static bool HasEnd(Line line, XYZ point) => line.GetEndPoint(0).DistanceTo(point) < 1e-6 || line.GetEndPoint(1).DistanceTo(point) < 1e-6;
    private static string Profiles(MEPCurve run)
    {
        string Size(Connector c) => c.Shape switch
        {
            ConnectorProfileType.Round => FormattableString.Invariant($"R:{c.Radius:R}"),
            ConnectorProfileType.Rectangular or ConnectorProfileType.Oval => FormattableString.Invariant($"{c.Shape}:{c.Width:R}:{c.Height:R}"),
            _ => throw new InvalidOperationException("Unsupported straight-run profile.")
        };
        return string.Join(";", Ends(run).Select(Size).OrderBy(s => s, StringComparer.Ordinal));
    }
    private static BomTrimResultRow Row(BomTrimItem item, string status, string reason) => new(item.Id, item.Category, item.Name, status, reason);
}
