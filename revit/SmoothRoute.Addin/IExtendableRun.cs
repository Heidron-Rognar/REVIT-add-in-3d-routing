using Autodesk.Revit.DB;

namespace SmoothRoute;

// An open run end whose element can simply be made longer instead of being joined with a fitting.
// Only a first route segment that continues along the run's own axis qualifies; anything else is a
// turn and keeps the existing elbow (or, on the paths that still need one, the union/coupling).
// Implemented by pipe, duct and conduit open ends; a mid-run branch is never extendable.
internal interface IExtendableRun
{
    ElementId SourceId { get; }

    // True when `nextPoint` continues the run straight on, so the run itself can absorb the leg.
    bool ContinuesStraight(XYZ nextPoint);

    // Move the picked open end to `newEnd` along the run's own axis, then verify everything that
    // must survive (far end, its neighbours, axis, profile, roll) before the caller commits.
    void ExtendTo(Document document, XYZ newEnd, double minimumMm);
}
