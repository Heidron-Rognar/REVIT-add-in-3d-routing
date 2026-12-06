using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

internal static class MepSourcePicker
{
    public static IRouteSource Pick(UIDocument uiDocument, bool branch)
    {
        var reference = uiDocument.Selection.PickObject(ObjectType.Element, new StraightSourceFilter(), branch
            ? "Pick an interior tee position on a straight PIPE, DUCT or CONDUIT. Same-size 90° branch; no split until Create."
            : "Pick a straight PIPE, DUCT or CONDUIT near the OPEN end to extend. No occupied fitting replacement.");
        return uiDocument.Document.GetElement(reference.ElementId) switch
        {
            Pipe => branch ? MidPipeConnection.Pick(uiDocument, reference) : ExistingPipeConnection.Pick(uiDocument, reference),
            Duct => DuctConnection.Pick(uiDocument, reference, branch),
            Conduit => ConduitConnection.Pick(uiDocument, reference, branch),
            _ => throw new ArgumentException("Choose a native straight pipe, conduit or round/rectangular duct, not a link/fitting/flex/fabrication part.")
        };
    }
    private sealed class StraightSourceFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => (element is Pipe or Duct or Conduit) &&
            element.Location is LocationCurve { Curve: Line };
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
