using Autodesk.Revit.DB;

namespace SmoothRoute;

// Compare physically connected openings in world coordinates. This never sets
// family parameters, rotates existing ducts or relaxes native duct-size checks.
internal static class ConnectorProfiles
{
    private const double SizeToleranceFeet = 0.001 / 304.8;
    public static bool SameOpening(Connector a, Connector b)
    {
        if (a.Domain != b.Domain || a.Shape != b.Shape) return false;
        if (a.Shape == ConnectorProfileType.Round) return Math.Abs(a.Radius - b.Radius) <= SizeToleranceFeet / 2;
        if (a.Shape != ConnectorProfileType.Rectangular) return false;
        var fa = a.CoordinateSystem; var fb = b.CoordinateSystem;
        return DuctGeometry.SameRectangularOpening(a.Width, a.Height, V(fa.BasisX), V(fa.BasisY),
            b.Width, b.Height, V(fb.BasisX), V(fb.BasisY), SizeToleranceFeet);
    }

    // How a fitting port reaches one of a run's ends: directly, or through the one reducer Revit may
    // add itself when NewTeeFitting/NewElbowFitting joins two sizes. Port is what touches the run.
    public static (Connector Port, Connector End)? Joined(Connector port, IReadOnlyList<Connector> runEnds)
    {
        if (runEnds.FirstOrDefault(port.IsConnectedTo) is { } direct) return (port, direct);
        foreach (var peer in port.AllRefs.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End &&
            c.Owner.Id != port.Owner.Id && port.IsConnectedTo(c)))
        {
            var reducer = (peer.Owner as FamilyInstance)?.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
                .Where(c => c.ConnectorType == ConnectorType.End).ToList();
            if (reducer is not { Count: 2 }) continue;
            var far = reducer.Single(c => c.Id != peer.Id);
            if (runEnds.FirstOrDefault(far.IsConnectedTo) is { } end) return (far, end);
        }
        return null;
    }

    public static string Describe(Connector connector)
    {
        var frame = connector.CoordinateSystem;
        var dimensions = connector.Shape switch
        {
            ConnectorProfileType.Round => FormattableString.Invariant($"diameter={connector.Radius * 2 * 304.8:0.######} mm"),
            ConnectorProfileType.Rectangular => FormattableString.Invariant($"W/H={connector.Width * 304.8:0.######}/{connector.Height * 304.8:0.######} mm"),
            _ => "unsupported profile"
        };
        return $"owner={connector.Owner.Id.Value} ({connector.Owner.Name}), port={connector.Id}, domain={connector.Domain}, shape={connector.Shape}, {dimensions}, X={Axis(frame.BasisX)}, Y={Axis(frame.BasisY)}";
    }
    private static string Axis(XYZ v) => FormattableString.Invariant($"({v.X:0.######},{v.Y:0.######},{v.Z:0.######})");
    private static RoutePoint V(XYZ p) => new(p.X, p.Y, p.Z);
}
