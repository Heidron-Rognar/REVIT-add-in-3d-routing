using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;

namespace SmoothRoute;

// Read-only snapshots for connected retained families and native MEP curves.
// These neighbors may be OUTSIDE the edit scope: a snapshot never authorizes editing them.
// Unknown geometry/read errors fail closed; bounds alone are not proof of no motion.
internal static class BomTrimStateReader
{
    public static bool TryRead(Element element, out BomTrimState? state, out string reason, bool allowElectricalPorts = false, bool keepDetail = false)
    {
        state = null;
        try
        {
            if (element is not (FamilyInstance or MEPCurve))
            { reason = "No supported connected-neighbor snapshot."; return false; }
            var tokens = new List<string>(); var budget = 120000;
            void Add(string token)
            {
                if (--budget < 0) throw new InvalidOperationException("Retained-element snapshot exceeds its geometry budget.");
                tokens.Add(token);
            }
            if (element.Location is LocationPoint location) Add("placement:" + Point(location.Point) + ":" + Number(location.Rotation));
            else if (element.Location is LocationCurve locationCurve) Add("placement:" + string.Join(";", locationCurve.Curve.Tessellate().Select(Point)));
            else throw new InvalidOperationException("No supported family placement.");
            if (element is FamilyInstance family)
            {
                var transform = family.GetTransform();
                Add("transform:" + Point(transform.Origin) + Point(transform.BasisX) + Point(transform.BasisY) + Point(transform.BasisZ));
            }
            Add($"state:{element.Pinned}:{element.GroupId.Value}:{element.AssemblyInstanceId.Value}:{element.DesignOption?.Id.Value}");
            // Physical geometry only. Invisible objects (reference planes, sketch curves, connector
            // helpers, system graphics) appear and change when a run is attached and are not the
            // family's shape, so they must not be reported as moved geometry.
            using var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false, ComputeReferences = false };
            var geometry = element.get_Geometry(options) ?? throw new InvalidOperationException("No family geometry.");
            void Read(GeometryElement collection, Transform t, int depth)
            {
                if (depth > 16) throw new InvalidOperationException("Nested family geometry exceeds the snapshot depth budget.");
                foreach (var item in collection)
                {
                    switch (item)
                    {
                        case GeometryInstance instance:
                            using (var symbol = instance.GetSymbolGeometry()) Read(symbol, t.Multiply(instance.Transform), depth + 1);
                            break;
                        case Solid solid:
                            {
                                var box = solid.GetBoundingBox();
                                Add("solid:" + Number(solid.Volume) + ":" + Number(solid.SurfaceArea) +
                                    ":faces:" + solid.Faces.Size + ":edges:" + solid.Edges.Size +
                                    ":box:" + Point(t.OfPoint(box.Min)) + Point(t.OfPoint(box.Max)));
                                foreach (Face face in solid.Faces)
                                {
                                    Add("face:" + face.MaterialElementId.Value + ":loops:" + face.EdgeLoops.Size);
                                    if (solid.Faces.Size > 20000) throw new InvalidOperationException("Face count exceeds the snapshot budget.");
                                }
                                break;
                            }
                        case Mesh mesh:
                            {
                                // No analytic volume or area on a raw mesh: count and extent only.
                                if (mesh.NumTriangles > 30000) throw new InvalidOperationException("Mesh exceeds the snapshot budget.");
                                var min = new XYZ(double.MaxValue, double.MaxValue, double.MaxValue);
                                var max = new XYZ(double.MinValue, double.MinValue, double.MinValue);
                                for (var i = 0; i < mesh.NumTriangles; i++)
                                {
                                    var triangle = mesh.get_Triangle(i);
                                    for (var v = 0; v < 3; v++)
                                    {
                                        var point = t.OfPoint(triangle.get_Vertex(v));
                                        min = new XYZ(Math.Min(min.X, point.X), Math.Min(min.Y, point.Y), Math.Min(min.Z, point.Z));
                                        max = new XYZ(Math.Max(max.X, point.X), Math.Max(max.Y, point.Y), Math.Max(max.Z, point.Z));
                                    }
                                }
                                Add("mesh:" + mesh.NumTriangles + ":box:" + Point(min) + Point(max));
                                break;
                            }
                        case Curve curve:
                            Add("curve:" + curve.GetType().FullName + ":" + string.Join(";", curve.Tessellate().Select(p => Point(t.OfPoint(p))))); break;
                        case PolyLine polyline:
                            Add("polyline:" + string.Join(";", polyline.GetCoordinates().Select(p => Point(t.OfPoint(p))))); break;
                        case Autodesk.Revit.DB.Point point:
                            Add("point:" + Point(t.OfPoint(point.Coord))); break;
                        default: throw new InvalidOperationException("Unsupported geometry snapshot type: " + item.GetType().FullName);
                    }
                }
            }
            using (geometry) Read(geometry, Transform.Identity, 0);
            // Material-takeoff state is hashed apart from the envelope so a material-only change is
            // reported as such instead of as "geometry changed".
            var materialTokens = new List<string>();
            void AddMaterial(string token)
            {
                if (--budget < 0) throw new InvalidOperationException("Retained-element snapshot exceeds its geometry budget.");
                materialTokens.Add(token);
            }
            foreach (var material in element.GetMaterialIds(false))
                AddMaterial($"material:{material.Value}:{Number(element.GetMaterialVolume(material))}:{Number(element.GetMaterialArea(material, false))}");
            foreach (var material in element.GetMaterialIds(true))
                AddMaterial($"paint:{material.Value}:{Number(element.GetMaterialArea(material, true))}");
            var links = new List<BomTrimLink>();
            var ports = new List<BomTrimPort>();
            var manager = (element is MEPCurve mepCurve ? mepCurve.ConnectorManager : (element as FamilyInstance)?.MEPModel?.ConnectorManager) ?? throw new InvalidOperationException("No connector manager.");
            var connectors = manager.Connectors.Cast<Connector>().ToArray();
            if (connectors.Length == 0 || connectors.Length > 1024) throw new InvalidOperationException("Missing or over-budget family connectors.");
            foreach (var connector in connectors)
            {
                if (connector.ConnectorType == ConnectorType.Logical) continue;
                var own = Port(connector, allowElectricalPorts);
                // Ports are state of their own: an attached run may flip the flow axis without
                // moving the opening, and that must not read as moved geometry.
                ports.Add(new BomTrimPort(PortPlane(connector, allowElectricalPorts), PortDirection(connector)));
                foreach (Connector other in connector.AllRefs)
                {
                    if (other.Owner.Id == element.Id || other.ConnectorType == ConnectorType.Logical) continue;
                    if (links.Count >= 4096) throw new InvalidOperationException("Connection snapshot exceeds its budget.");
                    links.Add(new(other.Owner.Id.Value, own + "->" + Port(other, allowElectricalPorts)));
                }
            }
            var parameters = new List<string>();
            foreach (Parameter parameter in element.Parameters)
            {
                if (parameters.Count >= 4096) throw new InvalidOperationException("Parameter snapshot exceeds its budget.");
                var value = parameter.StorageType switch
                {
                    StorageType.Double => parameter.AsDouble().ToString("R", CultureInfo.InvariantCulture),
                    StorageType.Integer => parameter.AsInteger().ToString(CultureInfo.InvariantCulture),
                    StorageType.ElementId => parameter.AsElementId().Value.ToString(CultureInfo.InvariantCulture),
                    StorageType.String => parameter.AsString() ?? "<null>",
                    StorageType.None => "<none>",
                    _ => throw new InvalidOperationException("Unknown parameter storage.")
                };
                parameters.Add($"{parameter.Id.Value}:{parameter.StorageType}:{parameter.HasValue}:{value}");
            }
            state = new(element.GetType().FullName!, element.GetTypeId().Value, Hash(tokens), Hash(materialTokens),
                Hash(parameters), links.ToArray(), ports.ToArray(),
                keepDetail && tokens.Count <= 200000 ? tokens.ToArray() : null);
            reason = "Complete retained-family snapshot."; return true;
        }
        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
        catch (Exception ex) { reason = "Could not verify retained state: " + ex.Message; return false; }
    }
    private static string Number(double value)
    {
        if (!double.IsFinite(value)) throw new InvalidOperationException("Non-finite snapshot coordinate.");
        // 0.0000001 internal feet (about 0.00003 mm), not a visible-motion tolerance.
        var rounded = Math.Round(value, 7, MidpointRounding.AwayFromZero);
        return (rounded == 0 ? 0 : rounded).ToString("R", CultureInfo.InvariantCulture);
    }
    private static string Point(XYZ point) => $"({Number(point.X)},{Number(point.Y)},{Number(point.Z)})";
    internal static string LinkPorts(Connector owner, Connector other) => Port(owner) + "->" + Port(other);
    internal static string Port(Connector connector, bool allowElectricalPorts = false) =>
        PortPlane(connector, allowElectricalPorts) + ":" + PortDirection(connector);
    internal static string PortDirection(Connector connector) => Point(connector.CoordinateSystem.BasisZ);
    internal static string PortPlane(Connector connector, bool allowElectricalPorts = false)
    {
        var frame = connector.CoordinateSystem;
        // Equipment may have physical electrical ports alongside piping/HVAC.
        // Snapshot their identity/classification/placement and links WITHOUT
        // requesting inapplicable pipe/duct Shape/Radius properties. Never use
        // these ports as route targets. Existing floor-cut snapshots stay strict.
        if (allowElectricalPorts && connector.Domain == Domain.DomainElectrical)
            return $"{connector.Domain}:{connector.ConnectorType}:electrical:{connector.ElectricalSystemType}:{Point(connector.Origin)}:{Point(frame.BasisX)}:{Point(frame.BasisY)}";
        var shape = connector.Shape;
        var profile = shape switch
        {
            ConnectorProfileType.Round => Number(connector.Radius),
            ConnectorProfileType.Rectangular or ConnectorProfileType.Oval => Number(connector.Width) + ":" + Number(connector.Height),
            _ => throw new InvalidOperationException("Unsupported connector profile in snapshot.")
        };
        return $"{connector.Domain}:{connector.ConnectorType}:{shape}:{profile}:{Point(connector.Origin)}:{Point(frame.BasisX)}:{Point(frame.BasisY)}";
    }
    private static string Hash(IEnumerable<string> tokens)
    {
        // Length framing avoids collisions from arbitrary parameter strings/newlines.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var token in tokens.OrderBy(t => t, StringComparer.Ordinal))
        {
            var bytes = Encoding.UTF8.GetBytes(token);
            hash.AppendData(Encoding.ASCII.GetBytes(bytes.Length.ToString(CultureInfo.InvariantCulture) + ":")); hash.AppendData(bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
