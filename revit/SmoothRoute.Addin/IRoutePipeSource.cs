using Autodesk.Revit.DB;

namespace SmoothRoute;

// Common commit boundary; the original end connector and the new mid-pipe tee keep separate
// snapshots/validation. No preview path is allowed to mutate the source.
internal interface IRoutePipeSource
{
    ElementId PipeId { get; }
    XYZ Origin { get; }
    ElementId TypeId { get; }
    ElementId SystemTypeId { get; }
    ElementId LevelId { get; }
    double DiameterMm { get; }
    double ElevationMm { get; }
    XYZ? DraftOutward { get; }
    XYZ? PerpendicularAxis { get; }
    string Label { get; }
    string CommitDescription { get; }
    void Validate(Document document);
    void ValidateDirection(XYZ nextPoint);
    ElementId Join(Document document, MEPCurve firstSegment, XYZ nextPoint);
    void VerifyConnection(Document document, MEPCurve firstSegment, ElementId fittingId);
}
