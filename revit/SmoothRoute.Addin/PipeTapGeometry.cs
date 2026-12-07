namespace SmoothRoute;

// Numeric snapshot only; physical connectivity comes from Revit IsConnectedTo, not proximity.
public readonly record struct PipeTapPortSnapshot(bool RoundPiping, bool IsEnd, double RadiusMm);

public static class PipeTapGeometry
{
    public static void ValidateBranchSize(double mainDiameterMm, double branchDiameterMm)
    {
        if (!double.IsFinite(mainDiameterMm) || !double.IsFinite(branchDiameterMm) ||
            mainDiameterMm <= 0 || branchDiameterMm <= 0 || branchDiameterMm > mainDiameterMm + 0.001)
            throw new ArgumentException("A pipe tap requires a positive branch diameter no larger than the main. No reducer or main resize is inserted.");
    }

    // Only the NEW branch's near endpoint may be seated on a tap port.
    // All coordinates/lengths are mm. No lateral move, extension through the
    // main, reversal or consumption of the far endpoint is permitted.
    public static void ValidateBranchSeat(RoutePoint anchor, RoutePoint far, RoutePoint port, RoutePoint outward, double minimumLengthMm)
    {
        static bool Finite(RoutePoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
        if (!Finite(anchor) || !Finite(far) || !Finite(port) || !Finite(outward) || !double.IsFinite(minimumLengthMm) || minimumLengthMm <= 0)
            throw new ArgumentException("Invalid pipe tap branch-seat geometry.");
        var length = RouteGeometry.Distance(anchor, far); var normalLength = RouteGeometry.Distance(new(0, 0, 0), outward);
        if (length <= minimumLengthMm || normalLength <= 1e-12) throw new ArgumentException("The pipe tap has no usable branch length or port direction.");
        var axis = ViewportGeometry.Scale(ViewportGeometry.Subtract(far, anchor), 1 / length);
        var offset = ViewportGeometry.Subtract(port, anchor); var along = ViewportGeometry.Dot(offset, axis);
        var foot = ViewportGeometry.Add(anchor, ViewportGeometry.Scale(axis, along));
        if (RouteGeometry.Distance(port, foot) > 0.0003048 || along < -0.0003048 || length - along <= minimumLengthMm ||
            ViewportGeometry.Dot(axis, ViewportGeometry.Scale(outward, 1 / normalLength)) < 1 - 1e-6)
            throw new ArgumentException("The free tap port is not on the requested branch centreline, faces the wrong way, or leaves insufficient branch length. No main/fitting move or dogleg is attempted.");
    }

    public static void ValidatePortPair(PipeTapPortSnapshot fitting, PipeTapPortSnapshot owner,
        bool physicallyConnected, bool mainAttachment)
    {
        if (!physicallyConnected)
            throw new ArgumentException("The tap port is not physically connected to its expected owner.");
        if (!fitting.RoundPiping || !owner.RoundPiping ||
            !double.IsFinite(fitting.RadiusMm) || !double.IsFinite(owner.RadiusMm) ||
            fitting.RadiusMm <= 0 || owner.RadiusMm <= 0)
            throw new ArgumentException("Tap mating ports must be physical round piping ports with positive finite radii.");
        if (mainAttachment)
        {
            if (owner.IsEnd)
                throw new ArgumentException("A tap must attach to an intermediate main connector, not a main endpoint.");
            // A spud's attachment opening and a pipe's body connector describe different
            // cross-sections. Do not compare that opening to the full main-pipe diameter.
            // Main diameter, unsplit geometry and old neighbors are checked separately.
        }
        else if (!owner.IsEnd || Math.Abs(fitting.RadiusMm - owner.RadiusMm) > 0.0003048)
            throw new ArgumentException("The tap branch must mate to a pipe endpoint of matching diameter; no reducer is allowed.");
    }

}
