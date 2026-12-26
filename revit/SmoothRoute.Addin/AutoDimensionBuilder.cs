using Autodesk.Revit.DB;

namespace SmoothRoute;

// Applies AutoDimensionSettings to a document: finds the enabled MEP categories
// and the grids visible in each target plan view, then creates native dimensions
// from every supported element center to the nearest grid (X to vertical grids,
// Y to horizontal grids). One transaction; a dimension Revit rejects is skipped
// and counted instead of rolling back the rest.
internal static class AutoDimensionBuilder
{
    private const double MmPerFoot = 304.8;
    private const double CenterlineToleranceFeet = 0.001;
    private const int MaxReferencesPerSide = 10;

    public sealed class Result
    {
        public int Views;
        public int Elements;
        public int Dimensions;
        public int Skipped;
        public string DimensionTypeName = string.Empty;
        public readonly List<string> SkipReasons = new();

        public string Summary() =>
            $"Created {Dimensions} dimension(s) for {Elements} element(s) in {Views} plan view(s).\n" +
            $"Style: \"{DimensionTypeName}\".\n" +
            (Skipped > 0
                ? $"Skipped {Skipped} dimension(s)/element(s). First reason: {SkipReasons[0]}\n"
                : string.Empty) +
            "One Undo removes all created dimensions and any new dimension type.";
    }

    private sealed record GridTarget(Grid Grid, AutoDimensionGridLine PlanLine, List<Reference> References);
    private sealed record ElementTarget(Element Element, XYZ Center, RoutePoint CenterMm, List<Reference> References);

    private sealed class ElementReadResult
    {
        public int Detected;
        public readonly List<ElementTarget> Targets = new();
        public readonly List<string> Skips = new();
    }

    public static Result Build(Document document, ViewPlan? activeView, AutoDimensionSettings settings)
    {
        if (document is null) throw new ArgumentNullException(nameof(document));
        if (settings is null) throw new ArgumentNullException(nameof(settings));
        if (settings.Validate() is { } validationError)
            throw new InvalidOperationException(validationError);

        var views = TargetViews(document, activeView, settings);
        if (views.Count == 0)
            throw new InvalidOperationException(settings.AllPlanViews
                ? "The project has no plan views. Open or create a floor or ceiling plan first."
                : "Open a plan view (floor or ceiling plan) first, or choose \"All plan views\" in the Auto Dimension window.");

        // Read everything before opening the transaction so a missing grid or
        // element set fails with a clear message and nothing is created.
        var perView = new List<(ViewPlan View, List<GridTarget> Grids, List<ElementTarget> Elements)>();
        var gridCount = 0;
        var detectedCount = 0;
        var elementCount = 0;
        var readSkips = new List<string>();
        foreach (var view in views)
        {
            var grids = ReadGrids(document, view);
            var read = ReadElements(document, view, settings);
            gridCount += grids.Count;
            detectedCount += read.Detected;
            elementCount += read.Targets.Count;
            readSkips.AddRange(read.Skips);
            perView.Add((view, grids, read.Targets));
        }
        if (gridCount == 0)
            throw new InvalidOperationException("No straight grids are visible in the target plan view(s). Add grids to the project first.");
        if (detectedCount == 0)
            throw new InvalidOperationException("No ducts, duct fittings, duct accessories, pipes, pipe fittings or pipe accessories are visible in the target plan view(s).");
        if (elementCount == 0)
            throw new InvalidOperationException("The detected elements have no supported straight centerline or point location. Curved runs and elements without a readable center are skipped.");

        var result = new Result { Skipped = readSkips.Count };
        result.SkipReasons.AddRange(readSkips.Take(3));

        using var transaction = new Transaction(document, "SmoothRoute — Auto Dimension");
        if (transaction.Start() != TransactionStatus.Started)
            throw new InvalidOperationException("Could not start the Auto Dimension transaction. Finish the active edit and retry.");

        var dimensionType = GetOrCreateDimensionType(document, settings, out var typeName);
        result.DimensionTypeName = typeName;

        foreach (var (view, grids, elements) in perView)
        {
            result.Views++;
            result.Elements += elements.Count;
            var gridLines = grids.Select(grid => grid.PlanLine).ToList();
            foreach (var target in elements)
            {
                if (settings.DimensionX)
                    AddDimension(document, view, dimensionType, target, grids, gridLines, measureX: true, result);
                if (settings.DimensionY)
                    AddDimension(document, view, dimensionType, target, grids, gridLines, measureX: false, result);
            }
        }

        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Revit did not commit the Auto Dimension transaction.");
        return result;
    }

    private static List<ViewPlan> TargetViews(Document document, ViewPlan? activeView, AutoDimensionSettings settings)
    {
        if (!settings.AllPlanViews)
            return activeView is null || activeView.IsTemplate
                ? new List<ViewPlan>()
                : new List<ViewPlan> { activeView };
        return new FilteredElementCollector(document)
            .OfClass(typeof(ViewPlan)).WhereElementIsNotElementType()
            .Cast<ViewPlan>().Where(view => !view.IsTemplate).ToList();
    }

    private static List<GridTarget> ReadGrids(Document document, ViewPlan view)
    {
        var grids = new List<GridTarget>();
        var collector = new FilteredElementCollector(document, view.Id)
            .OfClass(typeof(Grid)).WhereElementIsNotElementType();
        foreach (var grid in collector.Cast<Grid>())
        {
            if (grid.Curve is not Line line) continue; // Arcs have no single plan direction.
            var classified = AutoDimensionGeometry.ClassifyGridLine(ToMm(line.GetEndPoint(0)), ToMm(line.GetEndPoint(1)));
            if (classified is not { } planLine) continue;
            grids.Add(new GridTarget(grid, planLine, ReadGridReferences(grid, view)));
        }
        return grids;
    }

    private static List<Reference> ReadGridReferences(Grid grid, ViewPlan view)
    {
        var references = new List<Reference>();
        // A grid element reference is the reliable datum reference in current
        // Revit versions; curve references are retained as fallbacks for versions
        // and grid extent settings that expose them.
        AddElementReference(references, grid);
        foreach (var geometry in ReadGeometry(grid, view))
            if (geometry is Curve curve) AddReference(references, curve.Reference);
        try { AddReference(references, grid.Curve?.Reference); }
        catch { /* Some grid extents do not expose a curve reference. */ }
        return references;
    }

    private static ElementReadResult ReadElements(Document document, ViewPlan view, AutoDimensionSettings settings)
    {
        var categories = new List<BuiltInCategory>();
        if (settings.IncludeDucts) categories.Add(BuiltInCategory.OST_DuctCurves);
        if (settings.IncludeDuctFittings) categories.Add(BuiltInCategory.OST_DuctFitting);
        if (settings.IncludeDuctAccessories) categories.Add(BuiltInCategory.OST_DuctAccessory);
        if (settings.IncludePipes) categories.Add(BuiltInCategory.OST_PipeCurves);
        if (settings.IncludePipeFittings) categories.Add(BuiltInCategory.OST_PipeFitting);
        if (settings.IncludePipeAccessories) categories.Add(BuiltInCategory.OST_PipeAccessory);

        var result = new ElementReadResult();
        foreach (var category in categories)
        {
            var collector = new FilteredElementCollector(document, view.Id)
                .OfCategory(category).WhereElementIsNotElementType();
            foreach (Element element in collector)
            {
                result.Detected++;
                if (!TryCenter(element, out var center))
                {
                    result.Skips.Add($"{element.Name} in {view.Name}: no supported straight centerline or point location.");
                    continue;
                }
                var references = ReadElementReferences(element, center, view);
                result.Targets.Add(new ElementTarget(element, center, ToMm(center), references));
            }
        }
        return result;
    }

    private static bool TryCenter(Element element, out XYZ center)
    {
        center = null!;
        switch (element.Location)
        {
            case LocationCurve { Curve: Line line }:
                center = line.Evaluate(0.5, true);
                return IsFinite(center);
            case LocationPoint point:
                center = point.Point;
                return IsFinite(center);
            default:
                return false;
        }
    }

    // LocationCurve.Curve.Reference is often null for MEP curves. Use the
    // element's view-specific geometry to find the matching centerline reference,
    // and use family center references/point references for fittings and
    // accessories. Revit remains the final arbiter and an invalid candidate is
    // skipped rather than trusted.
    private static List<Reference> ReadElementReferences(Element element, XYZ center, ViewPlan view)
    {
        var references = new List<Reference>();
        if (element is FamilyInstance family)
        {
            // Strong/weak references may be arbitrary outer planes or lines.
            // Only the explicit center references are safe centerline candidates.
            AddFamilyReferences(references, family, FamilyInstanceReferenceType.CenterLeftRight);
            AddFamilyReferences(references, family, FamilyInstanceReferenceType.CenterFrontBack);
            AddNamedReference(references, family, "Center (Left/Right)");
            AddNamedReference(references, family, "Center (Front/Back)");
        }

        var locationLine = (element.Location as LocationCurve)?.Curve as Line;
        if (element.Location is LocationCurve location && location.Curve is not null)
        {
            try { AddReference(references, location.Curve.Reference); }
            catch { /* The location curve itself may not expose a reference. */ }
        }
        foreach (var geometry in ReadGeometry(element, view))
        {
            switch (geometry)
            {
                case Curve curve when locationLine is not null && SameCenterline(curve as Line, locationLine):
                    AddReference(references, curve.Reference);
                    break;
                case Point point when point.Coord.DistanceTo(center) <= CenterlineToleranceFeet:
                    AddReference(references, point.Reference);
                    break;
            }
        }
        // Do not use a generic element reference here: for a family it can
        // resolve to an origin or an outer face rather than the requested center.
        // An element without an explicit center reference is skipped by the caller.
        return references;
    }

    private static void AddFamilyReferences(List<Reference> references, FamilyInstance family, FamilyInstanceReferenceType type)
    {
        try
        {
            var candidates = family.GetReferences(type);
            if (candidates is null) return;
            foreach (var candidate in candidates) AddReference(references, candidate);
        }
        catch { /* A family need not expose every standard reference type. */ }
    }

    private static void AddNamedReference(List<Reference> references, FamilyInstance family, string name)
    {
        try { AddReference(references, family.GetReferenceByName(name)); }
        catch { /* Optional family reference name. */ }
    }

    private static bool SameCenterline(Line? candidate, Line location)
    {
        if (candidate is null) return false;
        var candidateDirection = candidate.Direction;
        var locationDirection = location.Direction;
        if (candidateDirection.GetLength() < 1e-9 || locationDirection.GetLength() < 1e-9) return false;
        candidateDirection = candidateDirection.Normalize();
        locationDirection = locationDirection.Normalize();
        if (Math.Abs(candidateDirection.DotProduct(locationDirection)) < 0.999) return false;
        // Parallel outer edges can have the same midpoint as the location
        // curve. Require collinearity as well, so an outer face/edge is not
        // mistaken for the element centerline.
        var offset = candidate.GetEndPoint(0).Subtract(location.GetEndPoint(0));
        if (offset.CrossProduct(locationDirection).GetLength() > CenterlineToleranceFeet) return false;
        var candidateMid = candidate.GetEndPoint(0).Add(candidate.GetEndPoint(1)).Multiply(0.5);
        var locationMid = location.GetEndPoint(0).Add(location.GetEndPoint(1)).Multiply(0.5);
        return candidateMid.DistanceTo(locationMid) <= CenterlineToleranceFeet;
    }

    private static List<GeometryObject> ReadGeometry(Element element, ViewPlan view)
    {
        var result = new List<GeometryObject>();
        try
        {
            using var options = new Options
            {
                ComputeReferences = true,
                IncludeNonVisibleObjects = true,
                View = view,
                DetailLevel = ViewDetailLevel.Fine
            };
            AddGeometry(result, element.get_Geometry(options));
        }
        catch { /* Geometry references are optional; other candidates remain. */ }
        return result;
    }

    private static void AddGeometry(List<GeometryObject> result, GeometryElement? geometry)
    {
        if (geometry is null) return;
        foreach (var item in geometry)
        {
            result.Add(item);
            if (item is not GeometryInstance instance) continue;
            try { AddGeometry(result, instance.GetInstanceGeometry()); }
            catch { /* Ignore an unreadable nested geometry instance. */ }
        }
    }

    private static void AddElementReference(List<Reference> references, Element element)
    {
        try { AddReference(references, new Reference(element)); }
        catch { /* Not every MEP element exposes an element-level reference. */ }
    }

    private static void AddReference(List<Reference> references, Reference? reference)
    {
        if (reference is not null) references.Add(reference);
    }

    private static void AddDimension(Document document, ViewPlan view, DimensionType dimensionType,
        ElementTarget target, List<GridTarget> grids, List<AutoDimensionGridLine> gridLines,
        bool measureX, Result result)
    {
        var index = AutoDimensionGeometry.NearestGridIndex(target.CenterMm, gridLines, measureX);
        if (index < 0)
        {
            Skip(result, $"No {(measureX ? "vertical" : "horizontal")} grid is visible in {view.Name}.");
            return;
        }
        var grid = grids[index];
        var intersection = AutoDimensionGeometry.GridPointAtAxis(target.CenterMm, grid.PlanLine, measureX);
        if (intersection is not { } gridPointMm)
        {
            Skip(result, $"Could not project the element center onto a grid in {view.Name}.");
            return;
        }

        // Revit dimensions are view-specific. Put both ends on the plan's
        // projection plane and force the line to the requested model X or Y
        // direction; a nearest-point diagonal would dimension the wrong axis.
        XYZ center, gridPoint;
        try
        {
            center = ProjectToView(target.Center, view);
            gridPoint = ProjectToView(ToXyz(gridPointMm), view);
        }
        catch (Exception ex)
        {
            Skip(result, $"Could not place the {(measureX ? "X" : "Y")} dimension on the plan view {view.Name}: {ex.Message}");
            return;
        }
        var delta = gridPoint.Subtract(center);
        delta = measureX ? new XYZ(delta.X, 0, 0) : new XYZ(0, delta.Y, 0);
        if (delta.GetLength() < 1e-7)
        {
            Skip(result, $"The element center already lies on the selected grid in {view.Name}; a zero dimension was not created.");
            return;
        }

        Line dimensionLine;
        try { dimensionLine = Line.CreateBound(center, center.Add(delta)); }
        catch (Exception ex)
        {
            Skip(result, $"Could not build the {(measureX ? "X" : "Y")} dimension line in {view.Name}: {ex.Message}");
            return;
        }

        var elementReferences = target.References.Take(MaxReferencesPerSide).ToList();
        var gridReferences = grid.References.Take(MaxReferencesPerSide).ToList();
        string? lastError = null;
        foreach (var elementReference in elementReferences)
        {
            foreach (var gridReference in gridReferences)
            {
                try
                {
                    var references = new ReferenceArray();
                    references.Append(elementReference);
                    references.Append(gridReference);
                    var dimension = document.Create.NewDimension(view, dimensionLine, references, dimensionType);
                    if (dimension is null)
                    {
                        lastError = "Revit returned no dimension.";
                        continue;
                    }
                    result.Dimensions++;
                    return;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }
            }
        }
        Skip(result, $"Could not create the {(measureX ? "X" : "Y")} dimension in {view.Name}: {lastError ?? "no usable geometry references"}.");
    }

    private static XYZ ProjectToView(XYZ point, ViewPlan view)
    {
        var normal = view.ViewDirection ?? throw new InvalidOperationException("The plan view has no view direction.");
        var viewOrigin = view.Origin;
        // View.Origin is documented as not meaningful for plan views. Use the
        // associated level's elevation when available, retaining only the
        // origin's in-plane coordinates and replacing its unreliable Z value.
        var origin = view.GenLevel is { } level && viewOrigin is not null
            ? new XYZ(viewOrigin.X, viewOrigin.Y, level.Elevation)
            : viewOrigin;
        if (origin is null) throw new InvalidOperationException("The plan view has no projection origin.");
        var distance = point.Subtract(origin).DotProduct(normal);
        return point.Subtract(normal.Multiply(distance));
    }

    private static void Skip(Result result, string reason)
    {
        result.Skipped++;
        if (result.SkipReasons.Count < 3) result.SkipReasons.Add(reason);
    }

    // The user's style name, font and size become a project dimension type. An
    // exact or numeric-suffixed linear type from the same naming scheme is reused
    // only when its font and size already match; a user's type is never modified.
    private static DimensionType GetOrCreateDimensionType(Document document, AutoDimensionSettings settings, out string usedName)
    {
        var sizeFeet = AutoDimensionSettings.MmToFeet(settings.FontSizeMm);
        var name = settings.StyleName.Trim();

        var existing = FindDimensionType(document, name, settings.FontFamily, sizeFeet);
        if (existing is not null)
        {
            usedName = existing.Name;
            return existing;
        }

        var defaultType = DefaultLinearType(document)
            ?? throw new InvalidOperationException("The project has no usable linear dimension type.");
        var unique = UniqueName(document, name);
        var created = defaultType.Duplicate(unique) as DimensionType
            ?? throw new InvalidOperationException("Revit could not create the dimension type.");
        try
        {
            if (!string.Equals(created.Name, unique, StringComparison.Ordinal)) created.Name = unique;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Revit could not name the new dimension type \"{unique}\": {ex.Message}", ex);
        }
        SetParameter(created, BuiltInParameter.TEXT_FONT, settings.FontFamily);
        SetParameter(created, BuiltInParameter.TEXT_SIZE, sizeFeet);
        if (!Matches(created, settings.FontFamily, sizeFeet))
            throw new InvalidOperationException(
                $"Revit did not retain the requested font/size for \"{unique}\". The font may be unavailable or was substituted; choose an installed font and try again.");
        usedName = created.Name;
        return created;
    }

    private static DimensionType? DefaultLinearType(Document document)
    {
        var defaultId = document.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType);
        if (defaultId != ElementId.InvalidElementId
            && document.GetElement(defaultId) is DimensionType defaultType
            && HasUsableLinearParameters(defaultType)) return defaultType;
        return new FilteredElementCollector(document)
            .OfClass(typeof(DimensionType)).WhereElementIsElementType().Cast<DimensionType>()
            .FirstOrDefault(HasUsableLinearParameters);
    }

    private static bool HasUsableLinearParameters(DimensionType type)
    {
        try
        {
            return type.StyleType == DimensionStyleType.Linear
                && type.ParametersMap is { Size: > 0 }
                && type.get_Parameter(BuiltInParameter.TEXT_FONT) is { StorageType: StorageType.String }
                && type.get_Parameter(BuiltInParameter.TEXT_SIZE) is { StorageType: StorageType.Double };
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static DimensionType? FindDimensionType(Document document, string name, string fontFamily, double sizeFeet)
    {
        var candidates = new FilteredElementCollector(document)
            .OfClass(typeof(DimensionType)).WhereElementIsElementType().Cast<DimensionType>().ToList();
        // Prefer the exact requested name, then the numeric names this command
        // may have created on an earlier run. Matches also excludes non-linear
        // and unreadable types without allowing an exception to abort the run.
        return candidates.FirstOrDefault(candidate =>
                   string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
                   && Matches(candidate, fontFamily, sizeFeet))
               ?? candidates.FirstOrDefault(candidate =>
                   AutoDimensionSettings.IsStyleNameOrGeneratedSuffix(candidate.Name, name)
                   && Matches(candidate, fontFamily, sizeFeet));
    }

    private static string UniqueName(Document document, string baseName)
    {
        if (!DimensionTypeNameExists(document, baseName)) return baseName;
        for (var suffix = 2; ; suffix++)
        {
            var candidate = baseName + " " + suffix;
            if (!DimensionTypeNameExists(document, candidate)) return candidate;
        }
    }

    private static bool DimensionTypeNameExists(Document document, string name) =>
        new FilteredElementCollector(document)
            .OfClass(typeof(DimensionType)).WhereElementIsElementType().Cast<DimensionType>()
            .Any(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));

    private static bool Matches(DimensionType type, string fontFamily, double sizeFeet)
    {
        try
        {
            if (type.StyleType != DimensionStyleType.Linear) return false;
            var font = type.get_Parameter(BuiltInParameter.TEXT_FONT);
            var size = type.get_Parameter(BuiltInParameter.TEXT_SIZE);
            return font is { StorageType: StorageType.String } && size is { StorageType: StorageType.Double }
                && string.Equals(font.AsString(), fontFamily, StringComparison.OrdinalIgnoreCase)
                && Math.Abs(size.AsDouble() - sizeFeet) < 1e-9;
        }
        catch (Exception)
        {
            // An unreadable candidate is simply not safe to reuse.
            return false;
        }
    }

    private static void SetParameter(Element element, BuiltInParameter id, string value)
    {
        var parameter = element.get_Parameter(id)
            ?? throw new InvalidOperationException($"The dimension type has no {id} parameter.");
        if (parameter.StorageType != StorageType.String || !parameter.Set(value))
            throw new InvalidOperationException($"Revit rejected the dimension type {id} value.");
    }

    private static void SetParameter(Element element, BuiltInParameter id, double value)
    {
        var parameter = element.get_Parameter(id)
            ?? throw new InvalidOperationException($"The dimension type has no {id} parameter.");
        if (parameter.StorageType != StorageType.Double || !parameter.Set(value))
            throw new InvalidOperationException($"Revit rejected the dimension type {id} value.");
    }

    private static RoutePoint ToMm(XYZ point) => new(point.X * MmPerFoot, point.Y * MmPerFoot, point.Z * MmPerFoot);
    private static XYZ ToXyz(RoutePoint point) => new(point.X / MmPerFoot, point.Y / MmPerFoot, point.Z / MmPerFoot);
    private static bool IsFinite(XYZ point) => double.IsFinite(point.X) && double.IsFinite(point.Y) && double.IsFinite(point.Z);
}
