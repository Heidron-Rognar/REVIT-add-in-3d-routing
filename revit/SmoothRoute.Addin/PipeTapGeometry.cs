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
