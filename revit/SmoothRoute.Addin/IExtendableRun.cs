using Autodesk.Revit.DB;

namespace SmoothRoute;

// An open run end whose element can simply be made longer instead of being joined with a fitting.
// Only a same-size first segment along the run's own axis qualifies. A changed size needs a real
// transition: straight ahead for ducts, straight or behind the start elbow for pipes.
// Implemented by pipe, duct and conduit open ends; a mid-run branch is never extendable.
internal interface IExtendableRun
{
    ElementId SourceId { get; }
    // Only native open pipe and duct ends opt into size transitions.
    OpenEndSizing? Sizing => null;

    // Geometry only. The builder also checks Sizing before absorbing the leg.
    bool ContinuesStraight(XYZ nextPoint);

    // Move the picked open end to `newEnd` along the run's own axis, then verify everything that
    // must survive (far end, its neighbours, axis, profile, roll) before the caller commits.
    void ExtendTo(Document document, XYZ newEnd, double minimumMm);
}
