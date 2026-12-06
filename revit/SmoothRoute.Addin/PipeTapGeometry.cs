namespace SmoothRoute;

public static class PipeTapGeometry
{
    public static void ValidateBranchSize(double mainDiameterMm, double branchDiameterMm)
    {
        if (!double.IsFinite(mainDiameterMm) || !double.IsFinite(branchDiameterMm) ||
            mainDiameterMm <= 0 || branchDiameterMm <= 0 || branchDiameterMm > mainDiameterMm + 0.001)
            throw new ArgumentException("A pipe tap requires a positive branch diameter no larger than the main. No reducer or main resize is inserted.");
    }
}
