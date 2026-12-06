using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

internal static class SystemFamilySizeReader
{
    public static string Read(Element element)
    {
        if (element is Pipe pipe)
            return SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Round, pipe.Diameter * 304.8) });
        var manager = element is MEPCurve curve ? curve.ConnectorManager : (element as FamilyInstance)?.MEPModel?.ConnectorManager;
        if (manager is null) return SystemFamilySize.Unknown;
        var ports = new List<SystemPortSize>(); var seen = 0;
        foreach (Connector connector in manager.Connectors)
        {
            if (++seen > 1024) throw new InvalidOperationException($"Size read exceeds 1,024 connectors on element {element.Id}; no partial count was produced.");
            if (connector.ConnectorType != ConnectorType.End || connector.Domain is not (Domain.DomainHvac or Domain.DomainPiping)) continue;
            switch (connector.Shape)
            {
                case ConnectorProfileType.Round:
                    ports.Add(new(SystemSizeShape.Round, connector.Radius * 2 * 304.8)); break;
                case ConnectorProfileType.Rectangular:
                    ports.Add(new(SystemSizeShape.Rectangular, connector.Width * 304.8, connector.Height * 304.8)); break;
                case ConnectorProfileType.Oval:
                    ports.Add(new(SystemSizeShape.Oval, connector.Width * 304.8, connector.Height * 304.8)); break;
                default: return SystemFamilySize.Unknown;
            }
        }
        return SystemFamilySize.Format(ports);
    }
}
