using Autodesk.Revit.DB;

namespace SmoothRoute;

// Common pipe/duct commit boundary; end connectors and interior tees keep separate
// snapshots/validation. No preview path is allowed to mutate the source.
internal interface IRouteSource
{
    ElementId SourceId { get; }
    bool IsPipe { get; }
    bool IsConduit { get; }
    XYZ Origin { get; }
    ElementId TypeId { get; }
    ElementId SystemTypeId { get; }
    ElementId LevelId { get; }
    double DiameterMm { get; }
    double WidthMm { get; }
    double HeightMm { get; }
    double ElevationMm { get; }
    XYZ? DraftOutward { get; }
    XYZ? PerpendicularAxis { get; }
    // Interior pipe mains may accept a 45° wye as well as a 90° tee first segment.
    bool Allows45Branch { get; }
    string Label { get; }
    string CommitDescription { get; }
    void Validate(Document document);
    void ValidateDirection(XYZ nextPoint);
    void PrepareSegment(Document document, MEPCurve segment, MEPCurve? previousSegment);
    void VerifySegment(MEPCurve segment);
    ElementId Join(Document document, MEPCurve firstSegment, XYZ nextPoint);
    void VerifyConnection(Document document, MEPCurve firstSegment, ElementId fittingId);
}
