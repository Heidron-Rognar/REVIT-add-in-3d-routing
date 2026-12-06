using Autodesk.Revit.DB;

namespace SmoothRoute;

// Read-only evidence, not an ID/category whitelist. The source run must already
// have a matching nonphysical dependent before any split edits take place.
internal static class BomTrimAuxiliaryReader
{
    internal const int DependencyLimit = 2048;
    public static HashSet<long> Dependents(Element element)
    {
        var ids = element.GetDependentElements(null);
        if (ids.Count > DependencyLimit) throw new InvalidOperationException("Dependent-element evidence exceeds its 2,048-ID budget.");
        return ids.Where(id => id != element.Id).Select(id => id.Value).ToHashSet();
    }
    public static bool TryRead(Element element, out BomTrimAuxiliaryEvidence evidence, out string schema, out string reason)
    {
        evidence = new(); schema = ""; reason = "";
        try
        {
            var bare = element.GetType() == typeof(Element);
            var emptyIdentity = element.Category is null && string.IsNullOrEmpty(element.Name) && element.GetTypeId() == ElementId.InvalidElementId;
            var noPresentation = !element.ViewSpecific && element.OwnerViewId == ElementId.InvalidElementId;
            var noPlacement = element.Location is null && !element.Pinned && element.GroupId == ElementId.InvalidElementId &&
                element.AssemblyInstanceId == ElementId.InvalidElementId && element.DesignOption is null;
            evidence = evidence with { BareElement = bare, EmptyIdentity = emptyIdentity, NoPresentation = noPresentation, NoPlacement = noPlacement };
            if (!bare || !emptyIdentity || !noPresentation || !noPlacement) { reason = "Not an unplaced, non-view, bare/unnamed/untyped Element."; return false; }
            using var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = true, ComputeReferences = false };
            using var geometry = element.get_Geometry(options);
            var noGeometry = element.get_BoundingBox(null) is null && (geometry is null || !geometry.Cast<GeometryObject>().Any()) &&
                element.GetMaterialIds(false).Count == 0 && element.GetMaterialIds(true).Count == 0;
            var noDependents = Dependents(element).Count == 0;
            evidence = evidence with { NoGeometryOrMaterials = noGeometry, NoOwnDependents = noDependents };
            if (!noGeometry || !noDependents) { reason = "Opaque Element has geometry/materials/bounds or dependents."; return false; }
            // Match parameter *schema*, not ID-valued parameter contents that
            // legitimately refer to the newly created owner. Values are not waived
            // on any retained fitting/neighbor by this auxiliary-only check.
            var parameters = element.Parameters.Cast<Parameter>().Take(257).ToArray();
            if (parameters.Length > 256) throw new InvalidOperationException("Opaque Element parameter schema exceeds its budget.");
            schema = string.Join(";", parameters.Select(p => $"{p.Id.Value}:{p.StorageType}:{p.IsReadOnly}").OrderBy(s => s, StringComparer.Ordinal));
            reason = "Read complete nonphysical dependent shape and parameter schema.";
            return true;
        }
        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
        catch (Exception ex) { reason = "Incomplete auxiliary evidence: " + ex.Message; return false; }
    }
}
