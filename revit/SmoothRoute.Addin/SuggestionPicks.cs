using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace SmoothRoute;

// Turns one pick into every connection terminal that pick could offer, so the user can choose
// "end → end", "end → middle", "middle → end" or "middle → middle" instead of letting the click
// position decide. The proposal maths is Revit-free (`SuggestionRouting`, `SuggestionSet`,
// `DuctRouteFrame`, `ConduitRouteRules`); this file only reads the model.
internal sealed record SuggestedRun(
    ElementId RunId,
    IReadOnlyList<RouteTerminal> EndTerminals,
    IReadOnlyList<RouteTerminal> MiddleTerminals,
    IReadOnlyList<RouteTerminal> MiddleWyeTerminals,
    bool PreferEnd,
    bool Takeoff,
    string Label,
    IReadOnlyList<(RoutePoint Point, DuctTerminalFrame Frame)> EndDuctFrames,
    DuctTerminalFrame? MiddleDuctFrame,
    RoutePoint LineStartMm,
    RoutePoint LineEndMm,
    double SafeStartClearanceMm,
    double SafeEndClearanceMm,
    ConduitTypeCapabilities? ConduitCapabilities = null)
{
    public bool CanEnd => EndTerminals.Count > 0;
    public bool CanMiddle => MiddleTerminals.Count > 0;
    public bool HasRectangularDuct => MiddleDuctFrame?.IsRectangular == true || EndDuctFrames.Count > 0;

    public DuctTerminalFrame? ResolveDuctFrame(RoutePoint terminalPoint, bool isEnd)
    {
        if (!isEnd) return MiddleDuctFrame;
        for (var i = 0; i < EndDuctFrames.Count; i++)
            if (RouteGeometry.Distance(EndDuctFrames[i].Point, terminalPoint) < 1.0)
                return EndDuctFrames[i].Frame;
        return null;
    }

    // Re-anchors middle terminals to an exact source origin (e.g. `middleSource.Origin`) so
    // `ViewportRouteDraft.Replace` always sees an exact zero-gap start point.
    public IReadOnlyList<RouteTerminal> ReanchorMiddle(RoutePoint originMm, bool includeWye)
    {
        var template = includeWye ? MiddleWyeTerminals : MiddleTerminals;
        return template.Select(t => t with { Point = originMm }).ToList();
    }

    // For a destination connected at its middle, also offer the perpendicular foot directly
    // across from each start terminal when that foot falls inside the safe tee zone. On two
    // parallel ducts, pipes or conduits this unlocks 0-elbow straight joins and single-plane
    // 4-elbow bridges over obstacles without losing the user's clicked station.
    public IReadOnlyList<RouteTerminal> MiddleTerminalsWithAligned(IReadOnlyList<RouteTerminal> starts)
    {
        if (MiddleTerminals.Count == 0 || starts.Count == 0) return MiddleTerminals;
        var runVec = ViewportGeometry.Subtract(LineEndMm, LineStartMm);
        var runLen = RouteGeometry.Distance(LineStartMm, LineEndMm);
        if (runLen <= SafeStartClearanceMm + SafeEndClearanceMm + 1.0) return MiddleTerminals;
        var axis = ViewportGeometry.Scale(runVec, 1 / runLen);
        var perps = BranchGeometry.PerpendicularDirections(axis);

        var combined = new List<RouteTerminal>(MiddleTerminals.Count + 8);
        foreach (var anchor in starts.Select(s => s.Point))
        {
            var t = ViewportGeometry.Dot(ViewportGeometry.Subtract(anchor, LineStartMm), axis);
            if (t < SafeStartClearanceMm || t > runLen - SafeEndClearanceMm) continue;
            var aligned = ViewportGeometry.Add(LineStartMm, ViewportGeometry.Scale(axis, t));
            if (MiddleTerminals.Any(m => RouteGeometry.Distance(m.Point, aligned) < 50) ||
                combined.Any(m => RouteGeometry.Distance(m.Point, aligned) < 50))
                continue;
            foreach (var dir in perps)
                combined.Add(new RouteTerminal(aligned, dir));
        }
        combined.AddRange(MiddleTerminals);
        return combined;
    }
}

internal static class SuggestionPicks
{
    // A pick this close to a free end is taken as "you meant the end" when the dialog needs a
    // default. The user can still choose the middle afterwards.
    private const double EndPickMm = 300;

    public static SuggestedRun Read(UIDocument uiDocument, Reference reference, bool takeoff)
    {
        var document = uiDocument.Document;
        var run = document.GetElement(reference.ElementId) as MEPCurve
            ?? throw new ArgumentException("Pick a straight pipe, duct or conduit. Suggestion routing does not connect equipment yet; use Snap finish · FAMILY CONNECTOR for that.");
        if (run.Pinned || run.GroupId != ElementId.InvalidElementId)
            throw new ArgumentException("Choose an editable, unpinned, ungrouped run.");
        if (run.Location is not LocationCurve { Curve: Line line })
            throw new ArgumentException("Choose a straight native run, not a flex, curved or fabrication element.");
        var ends = run.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End).ToList();
        if (ends.Count != 2) throw new ArgumentException("Use a straight run with exactly two end connectors and no existing taps.");
        var category = run is Pipe ? "PIPE" : run is Conduit ? "CONDUIT" : "DUCT";
        var view = uiDocument.ActiveView;
        var pick = reference.GlobalPoint;
        var size = MaxSizeMm(ends);
        var clearance = Math.Max(100, Math.Max(2 * size, document.Application.ShortCurveTolerance * 304.8 * 1.01));
        var lineStartMm = Mm(line.GetEndPoint(0));
        var lineEndMm = Mm(line.GetEndPoint(1));
        var runLengthMm = RouteGeometry.Distance(lineStartMm, lineEndMm);
        var conduitCapabilities = run is Conduit
            ? SuggestionContent.ReadConduitCapabilities(document, run.GetTypeId())
            : null;
        var minTurnStubMm = run is Conduit
            ? Math.Max(2 * clearance, 1.5 * SuggestionFitRoom.ConduitBendRadiusMm(size))
            : 2 * clearance;
        var canTurnAtEnd = runLengthMm >= minTurnStubMm && (conduitCapabilities is null || conduitCapabilities.Value.HasBend);

        // Every free connector is a candidate end. A connected connector cannot be one.
        var endTerminals = new List<RouteTerminal>(2);
        var endDuctFrames = new List<(RoutePoint Point, DuctTerminalFrame Frame)>(2);
        var nearestFreeEndMm = double.MaxValue;
        foreach (var end in ends.Where(c => !c.IsConnected))
        {
            var origin = Mm(end.Origin);
            var outward = Direction(end.CoordinateSystem.BasisZ);
            endTerminals.Add(new RouteTerminal(origin, outward, AllowTurnAtTerminal: canTurnAtEnd));
            if (run is Duct && end.Shape == ConnectorProfileType.Rectangular)
            {
                endDuctFrames.Add((origin, new DuctTerminalFrame(
                    IsRectangular: true, IsBranch: false,
                    WidthMm: end.Width * 304.8, HeightMm: end.Height * 304.8,
                    TangentOrAxis: outward, WidthAxis: Direction(end.CoordinateSystem.BasisX))));
            }
            nearestFreeEndMm = Math.Min(nearestFreeEndMm, RouteGeometry.Distance(origin, Mm(pick)));
        }

        DuctTerminalFrame? middleDuctFrame = null;
        if (run is Duct)
        {
            var profile = ends.OrderBy(c => c.Origin.DistanceTo(line.GetEndPoint(1))).First();
            if (profile.Shape == ConnectorProfileType.Rectangular)
            {
                middleDuctFrame = new DuctTerminalFrame(
                    IsRectangular: true, IsBranch: true,
                    WidthMm: profile.Width * 304.8, HeightMm: profile.Height * 304.8,
                    TangentOrAxis: Direction(line.Direction),
                    WidthAxis: Direction(profile.CoordinateSystem.BasisX));
            }
        }

        // Compute safe end clearances for splitting a tee: a duct or conduit end that is already
        // connected to an existing fitting needs extra collar/sweep room (`3.5 * size`, or `1.5 *`
        // conduit sweep leg) so two adjacent fittings never collide on the split stub.
        var startConnector = ends.OrderBy(c => RouteGeometry.Distance(Mm(c.Origin), lineStartMm)).First();
        var endConnector = ends.First(c => c.Id != startConnector.Id);
        var preferredConnectedClearance = run is Conduit
            ? Math.Max(3.5 * size, 1.5 * SuggestionFitRoom.ConduitBendRadiusMm(size))
            : 3.5 * size;
        var (safeStartMm, safeEndMm) = SafeMiddleClearances(
            run is Duct or Conduit, preferredConnectedClearance, clearance, runLengthMm,
            startConnector.IsConnected, endConnector.IsConnected);

        var middleTerminals = new List<RouteTerminal>(4);
        var middleWyeTerminals = new List<RouteTerminal>(12);
        var middleIssue = "";
        if (conduitCapabilities is { HasTee: false } noTee)
        {
            // "Conduit without Fittings" (or a conduit type with Tee = None) cannot be split with
            // a 3-port tee in Revit. Skipping doomed middle terminals lets clicking anywhere on
            // the conduit connect its free open end directly without a failed transaction.
            middleIssue = SuggestionContent.DescribeConduitTeeIssue(noTee);
        }
        else
        {
            try
            {
                var interior = BranchGeometry.ProjectPick(lineStartMm, lineEndMm, Mm(pick),
                    Direction(view.RightDirection), Direction(view.UpDirection), clearance);
                var axis = Direction(line.Direction);
                if (runLengthMm > safeStartMm + safeEndMm)
                {
                    var t = ViewportGeometry.Dot(ViewportGeometry.Subtract(interior, lineStartMm), axis);
                    var clampedT = Math.Clamp(t, safeStartMm, runLengthMm - safeEndMm);
                    interior = ViewportGeometry.Add(lineStartMm, ViewportGeometry.Scale(axis, clampedT));
                }
                middleTerminals.AddRange(BranchGeometry.PerpendicularDirections(axis)
                    .Select(direction => new RouteTerminal(interior, direction)));
                middleWyeTerminals.AddRange(middleTerminals);
                if (run is Pipe)
                    middleWyeTerminals.AddRange(BranchGeometry.WyeDirections(axis)
                        .Select(direction => new RouteTerminal(interior, direction, Is45Branch: true)));
            }
            catch (ArgumentException ex) { middleIssue = ex.Message; }
        }

        if (endTerminals.Count == 0 && middleTerminals.Count == 0)
            throw new ArgumentException($"Neither end of {category} {run.Id} is free and its middle cannot be branched here. {middleIssue}");
        var modes = endTerminals.Count == 0 ? "BRANCH ONLY"
            : middleTerminals.Count == 0 ? "FREE END ONLY"
            : $"END or BRANCH ({middleTerminals.Count} sides)";
        var label = $"{category} {run.Id} · {modes}";
        // Conduits strongly prefer open-end sweep connections unless the user explicitly clicked
        // well away from every free end on a conduit type that actually has a Tee family.
        var preferEnd = endTerminals.Count > 0 && (middleTerminals.Count == 0 || nearestFreeEndMm <= EndPickMm);
        return new SuggestedRun(run.Id, endTerminals, middleTerminals, middleWyeTerminals,
            PreferEnd: preferEnd, takeoff, label,
            endDuctFrames, middleDuctFrame, lineStartMm, lineEndMm, safeStartMm, safeEndMm, conduitCapabilities);
    }

    private static (double StartMm, double EndMm) SafeMiddleClearances(
        bool extraCollar, double preferredConnectedMm, double baseClearanceMm, double runLengthMm,
        bool startConnected, bool endConnected)
    {
        if (!extraCollar || (!startConnected && !endConnected) || runLengthMm <= 2 * baseClearanceMm)
            return (baseClearanceMm, baseClearanceMm);
        var preferred = Math.Max(baseClearanceMm, preferredConnectedMm);
        var wantStart = startConnected ? preferred : baseClearanceMm;
        var wantEnd = endConnected ? preferred : baseClearanceMm;
        if (wantStart + wantEnd <= runLengthMm) return (wantStart, wantEnd);
        if (startConnected && endConnected)
        {
            var half = Math.Max(baseClearanceMm, runLengthMm * 0.5);
            return (half, half);
        }
        var extra = Math.Max(0, runLengthMm - 2 * baseClearanceMm);
        return startConnected
            ? (baseClearanceMm + extra, baseClearanceMm)
            : (baseClearanceMm, baseClearanceMm + extra);
    }

    private static double MaxSizeMm(IEnumerable<Connector> ends) =>
        ends.Select(c => c.Shape == ConnectorProfileType.Round ? c.Radius * 2 * 304.8 : Math.Max(c.Width, c.Height) * 304.8)
            .DefaultIfEmpty(0).Max();

    internal static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    internal static RoutePoint Direction(XYZ p) => new(p.X, p.Y, p.Z);
}
