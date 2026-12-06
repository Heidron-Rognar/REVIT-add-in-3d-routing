using System.Globalization;
using SmoothRoute;

// No test packages or Autodesk installation required: dotnet run --project tests/SmoothRoute.CoreTests
var passed = 0;
void Check(string name, Action test)
{
    test();
    Console.WriteLine($"PASS {name}");
    passed++;
}
void Assert(bool condition)
{
    if (!condition) throw new Exception("Assertion failed.");
}
void Reject(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new Exception("Expected validation to reject the input.");
}

Check("parses 3D offsets and blank lines", () =>
{
    var points = RouteGeometry.ParseOffsets("0,0,0\r\n\n3000,0,0\n3000,0,1500");
    Assert(points.Count == 3 && points[2].Z == 1500);
});
Check("uses invariant decimals even on comma-decimal machines", () =>
{
    var previous = CultureInfo.CurrentCulture;
    try
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        Assert(RouteGeometry.ParseOffsets("0,0,0\n1000.5,0,-250.25")[1].X == 1000.5);
    }
    finally { CultureInfo.CurrentCulture = previous; }
});
Check("rejects invalid coordinates", () =>
{
    foreach (var text in new[] { "", "0,0,0", "1,0,0\n1000,0,0", "0,0,0\nNaN,0,0", "0,0,0\nInfinity,0,0", "0,0,0\n1,2", "0,0,0\n1,2,3,4" })
        Reject(() => RouteGeometry.ParseOffsets(text));
});
Check("limits point count", () => Reject(() => RouteGeometry.ParseOffsets(
    string.Join('\n', Enumerable.Repeat("0,0,0", RouteGeometry.MaxPoints + 1)))));
Check("merges straight runs", () =>
{
    var route = RouteGeometry.Normalize(new[] { new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 0), new RoutePoint(2000, 0, 0) }, 3);
    Assert(route.Count == 2 && route[1].X == 2000);
});
Check("keeps horizontal bends and vertical risers", () =>
{
    var route = RouteGeometry.Normalize(RouteGeometry.ParseOffsets("0,0,0\n3000,0,0\n3000,3000,0\n3000,3000,1500"), 3);
    Assert(route.Count == 4);
});
Check("rejects zero length and short segments", () =>
{
    Reject(() => RouteGeometry.Normalize(new[] { new RoutePoint(0, 0, 0), new RoutePoint(0, 0, 0) }, 3));
    Reject(() => RouteGeometry.Normalize(new[] { new RoutePoint(0, 0, 0), new RoutePoint(2, 0, 0) }, 3));
});
Check("rejects reversing routes", () => Reject(() => RouteGeometry.Normalize(
    RouteGeometry.ParseOffsets("0,0,0\n3000,0,0\n1500,0,0"), 3)));
Check("rejects nonfinite coordinates and invalid tolerance", () =>
{
    Reject(() => RouteGeometry.Normalize(new[] { new RoutePoint(0, 0, 0), new RoutePoint(double.NaN, 0, 0) }, 3));
    Reject(() => RouteGeometry.Normalize(new[] { new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 0) }, 0));
});
Check("straight extension uses a union in either model direction", () =>
{
    Assert(RouteGeometry.ClassifyStartConnection(new RoutePoint(1, 0, 0), new RoutePoint(3000, 0, 0)) == StartFittingKind.Union);
    Assert(RouteGeometry.ClassifyStartConnection(new RoutePoint(-1, 0, 0), new RoutePoint(-3000, 0, 0)) == StartFittingKind.Union);
});
Check("turns and vertical risers use elbows", () =>
{
    Assert(RouteGeometry.ClassifyStartConnection(new RoutePoint(1, 0, 0), new RoutePoint(0, 3000, 0)) == StartFittingKind.Elbow);
    Assert(RouteGeometry.ClassifyStartConnection(new RoutePoint(1, 0, 0), new RoutePoint(0, 0, 1500)) == StartFittingKind.Elbow);
    Assert(RouteGeometry.ClassifyStartConnection(new RoutePoint(1, 0, 0), new RoutePoint(3000, 3000, 0)) == StartFittingKind.Elbow);
});
Check("rejects extending back into the source pipe", () =>
    Reject(() => RouteGeometry.ClassifyStartConnection(new RoutePoint(1, 0, 0), new RoutePoint(-3000, 0, 0))));
Check("rejects invalid connection directions", () =>
{
    Reject(() => RouteGeometry.ClassifyStartConnection(new RoutePoint(0, 0, 0), new RoutePoint(3000, 0, 0)));
    Reject(() => RouteGeometry.ClassifyStartConnection(new RoutePoint(1, 0, 0), new RoutePoint(0, 0, 0)));
    Reject(() => RouteGeometry.ClassifyStartConnection(new RoutePoint(double.NaN, 0, 0), new RoutePoint(3000, 0, 0)));
});
Check("connection classification is independent of direction magnitude", () =>
    Assert(RouteGeometry.ClassifyStartConnection(new RoutePoint(10, 10, 0), new RoutePoint(3000, 3000, 0)) == StartFittingKind.Union));
Check("routing plane cycling wraps in both directions", () =>
{
    Assert(PlaneRouting.Cycle(RoutingPlane.XY) == RoutingPlane.XZ);
    Assert(PlaneRouting.Cycle(RoutingPlane.XZ) == RoutingPlane.YZ);
    Assert(PlaneRouting.Cycle(RoutingPlane.YZ) == RoutingPlane.XY);
    Assert(PlaneRouting.Cycle(RoutingPlane.XY, true) == RoutingPlane.YZ);
});
Check("plane projection keeps locked coordinate and uses latest anchor", () =>
{
    var anchor = new RoutePoint(125, 325, 1800);
    Assert(PlaneRouting.Constrain(new RoutePoint(1000, 500, 9000), anchor, RoutingPlane.XY, 250, false) == new RoutePoint(1125, 575, 1800));
    Assert(PlaneRouting.Constrain(new RoutePoint(1000, 9999, 3800), anchor, RoutingPlane.XZ, 250, true) == new RoutePoint(125, 325, 3800));
    Assert(PlaneRouting.Constrain(new RoutePoint(9999, 2325, 3800), anchor, RoutingPlane.YZ, 250, false) == new RoutePoint(125, 2325, 3800));
});
Check("plane snap rounds negative ties away from zero and rejects invalid snap", () =>
{
    Assert(PlaneRouting.Constrain(new RoutePoint(-125, -125, 0), new RoutePoint(0, 0, 0), RoutingPlane.XY, 250, false) == new RoutePoint(-250, -250, 0));
    Reject(() => PlaneRouting.Constrain(new RoutePoint(0, 0, 0), new RoutePoint(0, 0, 0), RoutingPlane.XY, 0, true));
});
Check("compass directions mean internal axes and choose a compatible vertical plane", () =>
{
    Assert(CompassRouting.Axis(CompassDirection.North) == (1, 1));
    Assert(CompassRouting.Axis(CompassDirection.South) == (1, -1));
    Assert(CompassRouting.Axis(CompassDirection.East) == (0, 1));
    Assert(CompassRouting.Axis(CompassDirection.West) == (0, -1));
    Assert(CompassRouting.Axis(CompassDirection.Up) == (2, 1));
    Assert(CompassRouting.Axis(CompassDirection.Down) == (2, -1));
    Assert(CompassRouting.PlaneFor(CompassDirection.North, RoutingPlane.XY) == RoutingPlane.YZ);
    Assert(CompassRouting.PlaneFor(CompassDirection.East, RoutingPlane.YZ) == RoutingPlane.XZ);
    Assert(CompassRouting.PlaneFor(CompassDirection.Up, RoutingPlane.XY) == RoutingPlane.XZ);
    Assert(CompassRouting.PlaneFor(CompassDirection.Down, RoutingPlane.YZ) == RoutingPlane.YZ);
});
Check("compass picks preserve the latest anchor and selected signed axis", () =>
{
    var anchor = new RoutePoint(125, -325, 1800);
    Assert(CompassRouting.Constrain(new RoutePoint(9000, 1675, 9900), anchor, CompassDirection.North) == new RoutePoint(125, 1675, 1800));
    Assert(CompassRouting.Constrain(new RoutePoint(9000, -2325, 9900), anchor, CompassDirection.South) == new RoutePoint(125, -2325, 1800));
    Assert(CompassRouting.Constrain(new RoutePoint(2125, 9900, 9900), anchor, CompassDirection.East) == new RoutePoint(2125, -325, 1800));
    Assert(CompassRouting.Constrain(new RoutePoint(-1875, 9900, 9900), anchor, CompassDirection.West) == new RoutePoint(-1875, -325, 1800));
    Assert(CompassRouting.Constrain(new RoutePoint(9000, 9900, 3800), anchor, CompassDirection.Up) == new RoutePoint(125, -325, 3800));
    Assert(CompassRouting.Constrain(new RoutePoint(9000, 9900, -200), anchor, CompassDirection.Down) == new RoutePoint(125, -325, -200));
    foreach (var direction in Enum.GetValues<CompassDirection>())
    {
        var (axis, sign) = CompassRouting.Axis(direction);
        var values = new[] { anchor.X, anchor.Y, anchor.Z }; values[axis] -= sign * 1000;
        Assert(CompassRouting.Constrain(new RoutePoint(values[0], values[1], values[2]), anchor, direction) == anchor);
    }
    Reject(() => CompassRouting.Constrain(new RoutePoint(double.NaN, 0, 0), anchor, CompassDirection.North));
});
Check("Tab prefix selects and toggles each direction without modifying route points", () =>
{
    foreach (var pair in new[] { ('N', CompassDirection.North), ('S', CompassDirection.South), ('E', CompassDirection.East),
        ('W', CompassDirection.West), ('U', CompassDirection.Up), ('D', CompassDirection.Down) })
    {
        var keys = new CompassShortcuts();
        keys.Cycle(false, 1000);
        Assert(keys.TryLetter(pair.Item1, 1100) && keys.Direction == pair.Item2);
        keys.Cycle(false, 2000);
        Assert(keys.TryLetter(pair.Item1, 2100) && keys.Direction is null);
    }
});
Check("Tab prefix is timed, one-shot, case-insensitive and cancelled on unrelated input", () =>
{
    var keys = new CompassShortcuts();
    Assert(!keys.TryLetter('N', 1000)); // No Tab, no direction change.
    keys.Cycle(false, 1000);
    Assert(!keys.TryLetter('N', 1000 + CompassShortcuts.PrefixTimeoutMs + 1));
    keys.Cycle(false, 3000);
    Assert(!keys.TryLetter('Q', 3100) && !keys.TryLetter('N', 3200));
    keys.Cycle(false, 4000);
    Assert(keys.TryLetter('n', 4100) && keys.Direction == CompassDirection.North);
    Assert(!keys.TryLetter('S', 4200) && keys.Direction == CompassDirection.North);
    keys.Cycle(false, 5000); keys.CancelPrefix();
    Assert(!keys.TryLetter('N', 5100));
});
Check("plain Tab clears a persistent lock; buttons do not arm a prefix; F releases a lock", () =>
{
    var keys = new CompassShortcuts();
    keys.Select(CompassDirection.East);
    Assert(keys.Direction == CompassDirection.East && keys.Plane == RoutingPlane.XZ);
    keys.Cycle(false, 1000);
    Assert(keys.Direction is null && keys.Plane == RoutingPlane.YZ);
    keys.Select(CompassDirection.North);
    keys.Cycle(false, 2000);
    Assert(keys.TryLetter('F', 2100) && keys.Direction is null);
    keys.Cycle(false, 3000, armPrefix: false);
    Assert(!keys.TryLetter('N', 3100));
    keys.Select(CompassDirection.West);
    keys.Select(null);
    Assert(keys.Direction is null);
});
Console.WriteLine($"{passed} geometry tests passed. Revit integration still requires an in-host smoke test.");
