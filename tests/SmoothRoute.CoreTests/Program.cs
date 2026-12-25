using System.Globalization;
using SmoothRoute;

// No test packages or Autodesk installation required: dotnet run --project tests/SmoothRoute.CoreTests
var passed = 0;
IEnumerable<SystemFamilyKey> UnknownSizeKeys(params long[] types) => types.Select(id => new SystemFamilyKey(id, SystemFamilySize.Unknown));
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
void RejectTable(Action action)
{
    try { action(); }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return; }
    throw new Exception("Expected the table operation to reject the input.");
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
Check("sized routes preserve straight reducer locations and merge only equal sizes", () =>
{
    var points = new[] { new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 0), new RoutePoint(2000, 0, 0), new RoutePoint(3000, 0, 0) };
    var large = RouteSizeSpec.Round(100); var small = RouteSizeSpec.Round(50);
    var route = SizedRouteGeometry.Normalize(points, new[] { large, large, small }, 3);
    Assert(route.Points.Count == 3 && route.Points[1] == points[2]);
    Assert(route.Sizes.Count == 2 && route.Sizes[0] == large && route.Sizes[1] == small);
    var allSame = SizedRouteGeometry.Normalize(points, new[] { large, large, large }, 3);
    Assert(allSame.Points.Count == 2 && allSame.Sizes.Count == 1);
});
Check("sized bend inserts reducer lead before elbow and rejects insufficient straight", () =>
{
    var a = RouteSizeSpec.Rectangular(400, 200); var b = RouteSizeSpec.Rectangular(300, 200);
    var bend = new[] { new RoutePoint(0, 0, 0), new RoutePoint(2000, 0, 0), new RoutePoint(2000, 1000, 0) };
    var changed = SizedRouteGeometry.Normalize(bend, new[] { a, b }, 3);
    Assert(changed.Points.Count == 4 && changed.Sizes.Count == 3);
    Assert(changed.Points[2] == bend[1]);
    Assert(changed.Sizes[0] == a && changed.Sizes[1] == b && changed.Sizes[2] == b);
    Reject(() => SizedRouteGeometry.Normalize(new[] { bend[0], new RoutePoint(500, 0, 0), new RoutePoint(500, 1000, 0) }, new[] { a, b }, 3));
    Reject(() => SizedRouteGeometry.Normalize(bend, new[] { a }, 3));
    Reject(() => SizedRouteGeometry.Normalize(new[] { bend[0], new RoutePoint(1, 0, 0), bend[1] }, new[] { a, b }, 3));
    Assert(SizedRouteGeometry.Normalize(bend, new[] { a, a }, 3).Points.Count == 3);
});
Check("a size-changing bend leaves room for standard small-pipe fittings but never rejects a leg for it", () =>
{
    double Lead(double from, double to, double leg)
    {
        var points = new[] { new RoutePoint(0, 0, 0), new RoutePoint(leg, 0, 0), new RoutePoint(leg, 1000, 0) };
        return leg - SizedRouteGeometry.Normalize(points, new[] { RouteSizeSpec.Round(from), RouteSizeSpec.Round(to) }, 3).Points[1].X;
    }
    Assert(Math.Abs(Lead(25, 20, 1000) - 105) < 1e-9); // 51 mm reducer + 38 mm elbow; twice the size was only 50
    Assert(Math.Abs(Lead(25, 20, 150) - 75) < 1e-9);   // shorter leg: split it evenly
    Assert(Math.Abs(Lead(25, 20, 60) - 50) < 1e-9);    // still accepted, with the original lead
    Reject(() => Lead(25, 20, 52));
    Assert(Math.Abs(Lead(300, 50, 3000) - 600) < 1e-9); // twice the larger size already covers this
});
Check("a separate start reducer leaves room for standard fittings on both sides", () =>
{
    // ASME B16.9 mm: DN, tee centre-to-end, long-radius elbow, reducer end-to-end by its larger size.
    var sizes = new (double Dn, double Tee, double Elbow, double Reducer)[]
    {
        (20, 29, 38, 38), (25, 38, 38, 51), (32, 48, 48, 51), (40, 57, 57, 64), (50, 64, 76, 76), (65, 76, 95, 89), (80, 86, 114, 89),
        (100, 105, 152, 102), (125, 124, 190, 127), (150, 143, 229, 140), (200, 178, 305, 152), (250, 216, 381, 178), (300, 254, 457, 203)
    };
    foreach (var source in sizes)
        foreach (var route in sizes.Where(s => s.Dn != source.Dn))
        {
            var from = RouteSizeSpec.Round(source.Dn); var to = RouteSizeSpec.Round(route.Dn);
            var reducer = Math.Max(source.Reducer, route.Reducer);
            var starter = SizedRouteGeometry.StartLeadMm(from, to);
            Assert(starter > Math.Max(source.Tee, source.Elbow) + reducer);
            Assert(SizedRouteGeometry.SeparateStartLegMm(from, to) - starter > reducer + route.Elbow);
        }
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
// "Union" in the classifier means "continues the run", which RouteBuilder now turns into a
// lengthening of the run itself rather than a fitting — for pipes, ducts and conduits alike.
// Equipment ports are frequently left unclassified in the family ("UndefinedSystemType") and adopt
// the classification of whatever run is connected to them. That is the normal case for a fan coil
// or a pump, so it must not refuse the connection; a concrete different classification must.
Check("an unclassified equipment port accepts the route's system classification", () =>
{
    Assert(FamilySystemMatch.Accepts("Return.Hydronic", "UndefinedSystemType"));
    Assert(FamilySystemMatch.Accepts("Return.Hydronic", "Global"));
    Assert(FamilySystemMatch.Accepts("SupplyAir", "Fitting"));
    Assert(FamilySystemMatch.Accepts("SupplyAir", "SupplyAir"));
    // A CHWR (chilled water return) run: the same classification reaching us through the two
    // differently spelled Revit enums must not read as a mismatch.
    Assert(FamilySystemMatch.Accepts("Return.Hydronic", "HydronicReturn"));
    Assert(FamilySystemMatch.Accepts("HydronicReturn", "Return.Hydronic"));
    Assert(FamilySystemMatch.Accepts("Return.Hydronic", "RETURN.HYDRONIC"));
    Assert(FamilySystemMatch.Accepts("ReturnAir", "return.air"));
    Assert(!FamilySystemMatch.Accepts("Return.Hydronic", "HydronicSupply"));
    Assert(!FamilySystemMatch.Accepts("Return.Hydronic", "Supply.Hydronic"));
    Assert(!FamilySystemMatch.Accepts("", "UndefinedSystemType"));
    Assert(FamilySystemMatch.IsUnassigned("undefined.system.type") && !FamilySystemMatch.IsUnassigned("Return.Hydronic"));
    // Which system types may a port accept? This is what the system-type chooser offers, and what
    // the remembered default is checked against, so a coil cannot be routed into a supply system.
    Assert(FamilySystemMatch.PortAcceptsType("UndefinedSystemType", "Return.Hydronic"));
    Assert(FamilySystemMatch.PortAcceptsType("UndefinedSystemType", "SupplyAir"));
    Assert(FamilySystemMatch.PortAcceptsType("Global", "SupplyAir"));
    Assert(FamilySystemMatch.PortAcceptsType("Fitting", "Return.Hydronic"));
    Assert(FamilySystemMatch.PortAcceptsType("Return.Hydronic", "HydronicReturn"));
    Assert(FamilySystemMatch.PortAcceptsType("Return.Hydronic", "Return.Hydronic"));
    Assert(!FamilySystemMatch.PortAcceptsType("Return.Hydronic", "HydronicSupply"));
    Assert(!FamilySystemMatch.PortAcceptsType("SupplyAir", "ReturnAir"));
    Assert(!FamilySystemMatch.Accepts("Return.Hydronic", "Supply.Hydronic"));
    Assert(!FamilySystemMatch.Accepts("SupplyAir", "ReturnAir"));
    Assert(!FamilySystemMatch.Accepts(null, "UndefinedSystemType"));
    Assert(FamilySystemMatch.Explain("Return.Hydronic", "UndefinedSystemType").Contains("adopts the route's"));
    Assert(FamilySystemMatch.Explain("Return.Hydronic", "Supply.Hydronic").Contains("classified Supply.Hydronic"));
    Assert(FamilySystemMatch.Explain(null, "Global").Contains("no usable classification"));
    Assert(FamilySystemMatch.Explain("SupplyAir", "SupplyAir").Length == 0);
    Assert(FamilySystemMatch.Explain("Hyphenated.Name", "hyphenatedname").Length == 0);
});
Check("a straight continuation is classified as a run extension, in either model direction", () =>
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
Check("orthographic projection maps physical screen coordinates onto the last-point plane", () =>
{
    var bounds = new ScreenBounds(100, 200, 1100, 1200);
    Assert(ViewportGeometry.TryProject(new ScreenPosition(850, 450), bounds,
        new RoutePoint(0, 0, 0), new RoutePoint(1000, 1000, 0),
        new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), new RoutePoint(0, 0, 1),
        new RoutePoint(500, 500, 3300), RoutingPlane.XY, out var hit, out _));
    Assert(RouteGeometry.Distance(hit, new RoutePoint(750, 750, 3300)) < 1e-8);
    // Same normalized screen point on a DPI-scaled and repositioned rectangle.
    Assert(ViewportGeometry.TryProject(new ScreenPosition(1500, 1750), new ScreenBounds(0, 1000, 2000, 4000),
        new RoutePoint(0, 0, 0), new RoutePoint(1000, 1000, 0),
        new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), new RoutePoint(0, 0, 1),
        new RoutePoint(500, 500, 3300), RoutingPlane.XY, out var scaledHit, out _));
    Assert(RouteGeometry.Distance(scaledHit, hit) < 1e-8);
});
Check("projection respects rotated view axes and vertical routing planes", () =>
{
    var bounds = new ScreenBounds(0, 0, 1000, 1000);
    Assert(ViewportGeometry.TryProject(new ScreenPosition(750, 250), bounds,
        new RoutePoint(1000, 0, 0), new RoutePoint(0, 1000, 0),
        new RoutePoint(0, 1, 0), new RoutePoint(-1, 0, 0), new RoutePoint(0, 0, 1),
        new RoutePoint(0, 0, 1800), RoutingPlane.XY, out var hit, out _));
    Assert(RouteGeometry.Distance(hit, new RoutePoint(250, 750, 1800)) < 1e-8);
    Assert(ViewportGeometry.TryProject(new ScreenPosition(500, 500), bounds,
        new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 1000),
        new RoutePoint(1, 0, 0), new RoutePoint(0, 0, 1), new RoutePoint(0, 1, 0),
        new RoutePoint(3000, 2000, 1800), RoutingPlane.XZ, out hit, out _));
    Assert(RouteGeometry.Distance(hit, new RoutePoint(500, 2000, 500)) < 1e-8);
});
Check("projection refuses edge-on planes, outside picks and invalid screen rectangles", () =>
{
    bool Project(ScreenPosition cursor, ScreenBounds bounds, RoutingPlane plane, out string reason) =>
        ViewportGeometry.TryProject(cursor, bounds, new RoutePoint(0, 0, 0), new RoutePoint(1000, 1000, 0),
            new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), new RoutePoint(0, 0, 1),
            new RoutePoint(0, 0, 1800), plane, out _, out reason);
    Assert(!Project(new ScreenPosition(500, 500), new ScreenBounds(0, 0, 1000, 1000), RoutingPlane.XZ, out var reason) && reason.Contains("edge-on"));
    Assert(!Project(new ScreenPosition(1500, 500), new ScreenBounds(0, 0, 1000, 1000), RoutingPlane.XY, out _));
    Assert(!Project(new ScreenPosition(0, 0), new ScreenBounds(0, 0, 0, 0), RoutingPlane.XY, out _));
});
Check("viewport draft rejects invalid candidates atomically and protects its anchor", () =>
{
    var draft = new ViewportRouteDraft(new RoutePoint(125, 325, 1800), new RoutePoint(1, 0, 0), 3);
    Reject(() => draft.Accept(new RoutePoint(125, 325, 1800)));
    Reject(() => draft.Accept(new RoutePoint(-1875, 325, 1800)));
    Assert(draft.Points.Count == 1);
    draft.Accept(new RoutePoint(2125, 325, 1800));
    draft.Compass.Select(CompassDirection.Up);
    var rise = draft.Constrain(new RoutePoint(9999, 9999, 3800));
    Assert(rise == new RoutePoint(2125, 325, 3800));
    draft.Accept(rise);
    Assert(draft.Points.Count == 3 && draft.Anchor == rise);
    draft.Undo(); draft.Undo(); draft.Undo();
    Assert(draft.Points.Count == 1 && draft.Anchor == new RoutePoint(125, 325, 1800));
    Reject(() => draft.SetSnap(0));
});
Check("viewport draft bounds and point limits fail without partial acceptance", () =>
{
    var draft = new ViewportRouteDraft(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0), 3);
    Reject(() => draft.Accept(new RoutePoint(100001, 0, 0)));
    for (var i = 1; i < RouteGeometry.MaxPoints; i++) draft.Accept(new RoutePoint(i * 250, 0, 0));
    Assert(draft.Points.Count == 200);
    Reject(() => draft.Accept(new RoutePoint(50000, 0, 0)));
    Assert(draft.Points.Count == 200);
});
Check("preview contains a last-point plane, pipe wireframe and separate candidate ink", () =>
{
    var points = new[] { new RoutePoint(0, 0, 1800), new RoutePoint(2000, 0, 1800) };
    var lines = ViewportGeometry.BuildPreview(points, new RoutePoint(2000, 0, 3800), true, RoutingPlane.XZ, 100, 500);
    var grid = lines.Where(line => line.Ink is PreviewInk.Plane or PreviewInk.AxisU or PreviewInk.AxisV).ToList();
    Assert(grid.Count == 18 && grid.All(line => line.A.Y == 0 && line.B.Y == 0));
    Assert(lines.Any(line => line.Ink == PreviewInk.Route) && lines.Any(line => line.Ink == PreviewInk.Candidate));
    Assert(ViewportGeometry.BuildPreview(points, new RoutePoint(-2000, 0, 1800), false, RoutingPlane.XY, 100, 500)
        .Any(line => line.Ink == PreviewInk.Invalid));
    Assert(!ViewportGeometry.BuildPreview(points, null, false, RoutingPlane.XY, 100, 500)
        .Any(line => line.Ink is PreviewInk.Candidate or PreviewInk.Invalid));
    Reject(() => ViewportGeometry.BuildPreview(points, null, false, RoutingPlane.XY, 0, 500));
});
Check("maximum preview stays safely inside the short-index buffer vertex range", () =>
{
    var points = Enumerable.Range(0, 200).Select(i => new RoutePoint(i * 250, 0, 1800)).ToList();
    var lines = ViewportGeometry.BuildPreview(points, new RoutePoint(50000, 0, 1800), true, RoutingPlane.XY, 100, 500);
    Assert(lines.Count * 2 < ushort.MaxValue);
});
Check("all viewport plane frames are orthonormal and cycle without altering legacy pad planes", () =>
{
    foreach (var plane in ViewportPlanes.All)
    {
        var f = ViewportPlanes.Frame(plane);
        Assert(Math.Abs(ViewportGeometry.Dot(f.U, f.U) - 1) < 1e-10);
        Assert(Math.Abs(ViewportGeometry.Dot(f.V, f.V) - 1) < 1e-10);
        Assert(Math.Abs(ViewportGeometry.Dot(f.Normal, f.Normal) - 1) < 1e-10);
        Assert(Math.Abs(ViewportGeometry.Dot(f.U, f.V)) < 1e-10);
        Assert(Math.Abs(ViewportGeometry.Dot(f.Normal, f.U)) < 1e-10);
        Assert(Math.Abs(ViewportGeometry.Dot(f.Normal, f.V)) < 1e-10);
        if (!ViewportPlanes.IsDiagonal(plane)) Assert(ViewportPlanes.Cycle(ViewportPlanes.Cycle(plane), true) == plane);
        else Assert(ViewportPlanes.CycleDiagonal(ViewportPlanes.CycleDiagonal(plane), true) == plane);
        Assert(!string.IsNullOrWhiteSpace(ViewportPlanes.Label(plane)));
    }
    var current = ViewportPlane.XY;
    var visited = new HashSet<ViewportPlane>();
    for (var i = 0; i < 3; i++) { visited.Add(current); current = ViewportPlanes.Cycle(current); }
    Assert(visited.Count == 3 && current == ViewportPlane.XY);
    current = ViewportPlane.VerticalNE; visited.Clear();
    for (var i = 0; i < 4; i++) { visited.Add(current); current = ViewportPlanes.CycleDiagonal(current); }
    Assert(visited.Count == 4 && current == ViewportPlane.VerticalNE);
    Assert(ViewportPlanes.Cycle(ViewportPlane.SlopeX) == ViewportPlane.XY);
    Assert(ViewportPlanes.Cycle(ViewportPlane.SlopeX, true) == ViewportPlane.YZ);
    Assert(PlaneRouting.Cycle(RoutingPlane.YZ) == RoutingPlane.XY);
    Reject(() => ViewportPlanes.Frame((ViewportPlane)100));
});
Check("projection and grid agree on every diagonal/sloped plane through an elevated anchor", () =>
{
    var anchor = new RoutePoint(10000, -5000, 3800);
    foreach (var plane in ViewportPlanes.All)
    {
        var f = ViewportPlanes.Frame(plane);
        var lower = ViewportGeometry.Add(anchor, ViewportGeometry.Scale(ViewportGeometry.Add(f.U, f.V), -1000));
        var upper = ViewportGeometry.Add(anchor, ViewportGeometry.Scale(ViewportGeometry.Add(f.U, f.V), 1000));
        Assert(ViewportGeometry.TryProject(new ScreenPosition(750, 250), new ScreenBounds(0, 0, 1000, 1000),
            lower, upper, f.U, f.V, f.Normal, anchor, plane, out var hit, out _));
        var expected = ViewportGeometry.Add(anchor, ViewportGeometry.Scale(ViewportGeometry.Add(f.U, f.V), 500));
        Assert(RouteGeometry.Distance(hit, expected) < 1e-8);
        var grid = ViewportGeometry.BuildPreview(new[] { anchor }, null, false, plane, 100, 500);
        Assert(grid.Count == 18);
        Assert(grid.SelectMany(line => new[] { line.A, line.B }).All(p =>
            Math.Abs(ViewportGeometry.Dot(ViewportGeometry.Subtract(p, anchor), f.Normal)) < 1e-8));
        // Looking along U makes this same plane edge-on: reject instead of unstable division.
        Assert(!ViewportGeometry.TryProject(new ScreenPosition(500, 500), new ScreenBounds(0, 0, 1000, 1000),
            lower, upper, f.V, f.Normal, f.U, anchor, plane, out _, out var reason) && reason.Contains("edge-on"));
    }
});
Check("viewport snapping and Ortho use local plane axes, not world XYZ", () =>
{
    var anchor = new RoutePoint(125, 325, 1800);
    foreach (var plane in ViewportPlanes.All)
    {
        var f = ViewportPlanes.Frame(plane);
        var hit = ViewportGeometry.Add(anchor, ViewportGeometry.Add(ViewportGeometry.Scale(f.U, 1234),
            ViewportGeometry.Add(ViewportGeometry.Scale(f.V, 740), ViewportGeometry.Scale(f.Normal, 99))));
        var snapped = ViewportPlanes.Constrain(hit, anchor, plane, 250, false);
        var expected = ViewportGeometry.Add(anchor, ViewportGeometry.Add(ViewportGeometry.Scale(f.U, 1250), ViewportGeometry.Scale(f.V, 750)));
        Assert(RouteGeometry.Distance(snapped, expected) < 1e-8);
        Assert(RouteGeometry.Distance(ViewportPlanes.Constrain(hit, anchor, plane, 250, true),
            ViewportGeometry.Add(anchor, ViewportGeometry.Scale(f.U, 1250))) < 1e-8);
    }
    var run = ViewportPlanes.Constrain(new RoutePoint(1000, 1000, 99), new RoutePoint(0, 0, 0), ViewportPlane.VerticalNE, 1000, true);
    Assert(Math.Abs(run.X - Math.Sqrt(0.5) * 1000) < 1e-8 && Math.Abs(run.X - run.Y) < 1e-8 && run.Z == 0);
    Reject(() => ViewportPlanes.Constrain(anchor, anchor, ViewportPlane.SlopeX, 0, true));
    Reject(() => ViewportPlanes.Constrain(anchor with { Z = double.NaN }, anchor, ViewportPlane.SlopeY, 250, false));
});
Check("diagonal plane selection, Tab and compass locks preserve clicked points", () =>
{
    var draft = new ViewportRouteDraft(new RoutePoint(125, 325, 1800), new RoutePoint(1, 0, 0), 3);
    draft.Accept(new RoutePoint(2125, 325, 1800));
    var before = draft.Points.ToArray();
    draft.SelectPlane(ViewportPlane.VerticalNE);
    Assert(draft.Plane == ViewportPlane.VerticalNE && draft.Compass.Direction is null);
    draft.CyclePlane(false, 100);
    Assert(draft.Plane == ViewportPlane.XY);
    Assert(draft.TryLetter('E', 101) && draft.Compass.Direction == CompassDirection.East && draft.Plane == ViewportPlane.XZ);
    draft.CyclePlane(false, 200);
    Assert(draft.TryLetter('E', 201) && draft.Compass.Direction is null && draft.Plane == ViewportPlane.XZ);
    draft.SelectPlane(ViewportPlane.SlopeX);
    var rise = draft.Constrain(new RoutePoint(4000, 325, 3675));
    Assert(Math.Abs((rise.X - draft.Anchor.X) - (rise.Z - draft.Anchor.Z)) < 1e-8);
    Assert(draft.Points.SequenceEqual(before));
    draft.CyclePlane(false, 300);
    Assert(draft.TryLetter('F', 301) && draft.Plane == ViewportPlane.XY);
    draft.CycleDiagonalPlane(false);
    Assert(draft.Plane == ViewportPlane.SlopeY); // remembered diagonal, not reset by Tab's main-plane step
    draft.CyclePlane(false, 400); draft.CycleDiagonalPlane(false);
    Assert(draft.Plane == ViewportPlane.VerticalNE && draft.Points.SequenceEqual(before));
});
Check("Space navigation resumes only after Space and all drag buttons release", () =>
{
    var state = new HoldNavigationState();
    Assert(state.Update(false, false, true) == HoldNavigationAction.None);
    state.Begin();
    Assert(state.Update(true, false, true) == HoldNavigationAction.None && state.IsHolding);
    Assert(state.Update(true, true, true) == HoldNavigationAction.None);
    Assert(state.Update(false, true, true) == HoldNavigationAction.None && state.IsHolding);
    Assert(state.Update(false, false, true) == HoldNavigationAction.ResumeRouting && !state.IsHolding);
    Assert(state.Update(false, false, true) == HoldNavigationAction.None); // no repeated resumes
});
Check("Space navigation never resumes over another app/dialog and cancellation disarms it", () =>
{
    var state = new HoldNavigationState();
    foreach (var space in new[] { true, false })
    foreach (var mouse in new[] { true, false })
    {
        state.Begin();
        Assert(state.Update(space, mouse, false) == HoldNavigationAction.Suspend && !state.IsHolding);
        Assert(state.Update(false, false, true) == HoldNavigationAction.None); // returning focus alone is insufficient
    }
    state.Begin(); state.Stop();
    Assert(state.Update(false, false, true) == HoldNavigationAction.None);
    state.Begin();
    Assert(state.Update(false, false, true) == HoldNavigationAction.ResumeRouting); // next session/gesture works
});
Check("Tab-Space prefix is one-shot, timed, reversible and can be cancelled before navigation", () =>
{
    var prefix = new PlaneShortcutPrefix();
    Assert(!prefix.TrySpace(100, out _)); // plain Space starts navigation
    prefix.Arm(100, false);
    Assert(prefix.TrySpace(101, out var reverse) && !reverse); // no navigation
    Assert(!prefix.TrySpace(102, out _)); // consumed
    prefix.Arm(200, true);
    Assert(prefix.TrySpace(200 + CompassShortcuts.PrefixTimeoutMs, out reverse) && reverse);
    prefix.Arm(200, false);
    Assert(!prefix.TrySpace(201 + CompassShortcuts.PrefixTimeoutMs, out _));
    prefix.Arm(300, false); prefix.Cancel();
    Assert(!prefix.TrySpace(301, out _)); // click, letter, control focus or unrelated key cancelled
    Assert(prefix.TrySpace(99999, out reverse, tabHeld: true, shiftDown: true) && reverse);
    Assert(prefix.TrySpace(100000, out reverse, tabHeld: true) && !reverse); // literal held Tab+Space chord
    prefix.Arm(400, false);
    Assert(!prefix.TrySpace(399, out _)); // clock rollback cannot arm navigation shortcut
    var draft = new ViewportRouteDraft(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0), 3);
    draft.CycleDiagonalPlane(false);
    Assert(draft.Plane == ViewportPlane.VerticalNE);
    draft.CyclePlane(false, 500); draft.CycleDiagonalPlane(false);
    Assert(draft.Plane == ViewportPlane.VerticalSE);
    var backwards = new ViewportRouteDraft(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0), 3);
    backwards.CycleDiagonalPlane(true);
    Assert(backwards.Plane == ViewportPlane.SlopeY);
});
Check("standalone viewport waits for a real start click and allows any initial route direction", () =>
{
    var draft = new ViewportRouteDraft(new RoutePoint(0, 0, 3800), null, 3, awaitingAnchor: true);
    Assert(draft.AwaitingAnchor && draft.ClickedCount == 0 && !draft.CanCommit);
    Reject(() => draft.Accept(new RoutePoint(double.NaN, 0, 3800)));
    Assert(draft.AwaitingAnchor && draft.ClickedCount == 0);
    var start = new RoutePoint(125, 325, 3800);
    draft.Accept(start);
    Assert(!draft.AwaitingAnchor && draft.ClickedCount == 1 && !draft.CanCommit && draft.Anchor == start);
    draft.Accept(start with { X = -1875 }); // no artificial +X source-direction restriction
    Assert(draft.CanCommit && draft.ClickedCount == 2 && draft.Points[0] == start);
    Reject(() => draft.Accept(start)); // real route reversal still rejected
    Assert(draft.ClickedCount == 2);
    Reject(() => new ViewportRouteDraft(start, new RoutePoint(1, 0, 0), 3, awaitingAnchor: true));
});
Check("standalone undo can repick the anchor; extensions still protect their connector", () =>
{
    var draft = new ViewportRouteDraft(new RoutePoint(0, 0, 1800), null, 3, awaitingAnchor: true);
    draft.Accept(new RoutePoint(500, 500, 1800)); draft.Accept(new RoutePoint(2500, 500, 1800));
    draft.SelectPlane(ViewportPlane.SlopeX);
    draft.Undo(); Assert(draft.ClickedCount == 1 && !draft.CanCommit);
    draft.Undo(); Assert(draft.AwaitingAnchor && draft.ClickedCount == 0 && draft.Plane == ViewportPlane.XY);
    draft.Undo(); Assert(draft.AwaitingAnchor && draft.Points.Count == 1);
    var nextStart = new RoutePoint(-500000, -500000, 1800);
    draft.Accept(nextStart); // the old visual seed does not bound the chosen start
    draft.Accept(nextStart with { Y = -502000 });
    Assert(draft.CanCommit && draft.Points[0] == nextStart);
    Reject(() => draft.Accept(nextStart with { Y = -602001 })); // extent measured from the NEW start
    var extension = new ViewportRouteDraft(nextStart, new RoutePoint(1, 0, 0), 3);
    extension.Undo(); Assert(!extension.AwaitingAnchor && extension.ClickedCount == 1);
    Reject(() => extension.Accept(nextStart with { X = -502000 })); // inherited reversal rule intact
});
Check("standalone pre-anchor preview is a plane, cursor cross and upright anchor cross, not a phantom pipe", () =>
{
    var seed = new RoutePoint(0, 0, 3800);
    var start = new RoutePoint(125, 325, 3800);
    var lines = ViewportGeometry.BuildAnchorPreview(seed, start, true, 500);
    // 18 grid lines + 3 anchor-cross axes + 2 cursor-cross lines.
    Assert(lines.Count == 23 && !lines.Any(line => line.Ink == PreviewInk.Route));
    Assert(lines.Count(line => line.Ink == PreviewInk.Candidate) == 2);
    // The grid and the cursor cross stay on the plane; the anchor cross is deliberately 3D so it
    // stays visible when the plane is edge-on (that is the whole point of the marker).
    Assert(lines.Where(line => line.Ink != PreviewInk.Anchor).All(line => line.A.Z == 3800 && line.B.Z == 3800));
    var cross = lines.Where(line => line.Ink == PreviewInk.Anchor).ToList();
    Assert(cross.Count == 3);
    Assert(cross.Any(line => Math.Abs(line.A.Z - 3800) > 1 && Math.Abs(line.B.Z - 3800) > 1)); // vertical leg
    Assert(ViewportGeometry.BuildAnchorPreview(seed, null, false, 500).Count == 21);
    Assert(ViewportGeometry.BuildAnchorPreview(seed, start, false, 500).Count(line => line.Ink == PreviewInk.Invalid) == 2);
    // A face-on guide grid is drawn on the requested plane, independently of the route plane:
    var facing = ViewportGeometry.BuildAnchorPreview(seed, null, false, 500, ViewportPlane.YZ, ViewportPlane.XY);
    Assert(facing.Count == 21 && facing.Where(line => line.Ink == PreviewInk.Plane).All(line => line.A.Z == line.B.Z));
});
Check("standalone start projection honors level plus offset without a native work plane", () =>
{
    var s = Math.Sqrt(0.5);
    var elevation = 3000d + 800d;
    Assert(ViewportGeometry.TryProject(new ScreenPosition(1, 1), new ScreenBounds(0, 0, 2, 2),
        new RoutePoint(-1000, -1000 * s, -1000 * s), new RoutePoint(1000, 1000 * s, 1000 * s),
        new RoutePoint(1, 0, 0), new RoutePoint(0, s, s), new RoutePoint(0, -s, s),
        new RoutePoint(0, 0, elevation), ViewportPlane.XY, out var hit, out _));
    Assert(RouteGeometry.Distance(hit, new RoutePoint(0, -3800, 3800)) < 1e-8);
});
Check("tee picking projects to the interior centreline and preserves the pipe's real elevation", () =>
{
    var hit = BranchGeometry.ProjectPick(new RoutePoint(0, 0, 3800), new RoutePoint(10000, 0, 3800),
        new RoutePoint(3500, 50, 0), new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), 200);
    Assert(hit == new RoutePoint(3500, 0, 3800)); // surface offset/pick Z do not move the centreline
    hit = BranchGeometry.ProjectPick(new RoutePoint(0, 0, 1800), new RoutePoint(0, 0, 11800),
        new RoutePoint(100, 0, 6300), new RoutePoint(1, 0, 0), new RoutePoint(0, 0, 1), 200);
    Assert(hit == new RoutePoint(0, 0, 6300)); // vertical pipe, seen in elevation
    hit = BranchGeometry.ProjectPick(new RoutePoint(0, 0, 1000), new RoutePoint(10000, 0, 2000),
        new RoutePoint(2500, 50, 0), new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), 200);
    Assert(hit == new RoutePoint(2500, 0, 1250)); // slope is inherited at the selected fraction
});
Check("tee picking rejects endpoints, near-end/short pipes and end-on/invalid picks", () =>
{
    var a = new RoutePoint(0, 0, 1800); var b = new RoutePoint(10000, 0, 1800);
    foreach (var x in new[] { -100d, 0d, 100d, 9900d, 10000d, 10100d })
        Reject(() => BranchGeometry.ProjectPick(a, b, new RoutePoint(x, 0, 0),
            new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), 200));
    Reject(() => BranchGeometry.ProjectPick(a, a with { X = 399 }, a, new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), 200));
    Reject(() => BranchGeometry.ProjectPick(a, b, a, new RoutePoint(0, 1, 0), new RoutePoint(0, 0, 1), 200));
    Reject(() => BranchGeometry.ProjectPick(a, b, a with { X = double.NaN }, new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), 200));
    Reject(() => BranchGeometry.ProjectPick(a, b, a, new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), 0));
});
Check("smart start classifies a run pick as interior only away from both ends", () =>
{
    var right = new RoutePoint(1, 0, 0); var up = new RoutePoint(0, 1, 0);
    var start = new RoutePoint(0, 0, 0); var end = new RoutePoint(6000, 0, 0);
    Assert(BranchGeometry.IsInteriorPick(start, end, new RoutePoint(3000, 0, 0), right, up, 300));
    Assert(BranchGeometry.IsInteriorPick(start, end, new RoutePoint(5000, 0, 0), right, up, 300));
    Assert(!BranchGeometry.IsInteriorPick(start, end, new RoutePoint(200, 0, 0), right, up, 300));
    Assert(!BranchGeometry.IsInteriorPick(start, end, new RoutePoint(5900, 0, 0), right, up, 300));
    Assert(!BranchGeometry.IsInteriorPick(start, end, new RoutePoint(-50, 0, 0), right, up, 300));
    Assert(!BranchGeometry.IsInteriorPick(start, end, new RoutePoint(6500, 0, 0), right, up, 300));
    // A run with no room for an interior split always falls back to the end pick.
    Assert(!BranchGeometry.IsInteriorPick(start, new RoutePoint(500, 0, 0), new RoutePoint(250, 0, 0), right, up, 300));
    // A vertical run is edge-on in a plan-style view: refuse rather than guess.
    Reject(() => BranchGeometry.IsInteriorPick(start, new RoutePoint(0, 0, 6000), new RoutePoint(0, 0, 3000), right, up, 300));
    Reject(() => BranchGeometry.IsInteriorPick(start, end, new RoutePoint(double.NaN, 0, 0), right, up, 300));
    Reject(() => BranchGeometry.IsInteriorPick(start, end, new RoutePoint(3000, 0, 0), right, up, 0));
});
Check("tee starts require true 90-degree branches, not inline/reverse/wye directions", () =>
{
    BranchGeometry.ValidatePerpendicular(new RoutePoint(10, 0, 0), new RoutePoint(0, 10, 10));
    BranchGeometry.ValidatePerpendicular(new RoutePoint(1, 0, 1), new RoutePoint(-1, 0, 1));
    foreach (var direction in new[] { new RoutePoint(1, 0, 0), new RoutePoint(-1, 0, 0), new RoutePoint(1, 1, 0),
        new RoutePoint(0, 0, 0), new RoutePoint(double.NaN, 1, 0) })
        Reject(() => BranchGeometry.ValidatePerpendicular(new RoutePoint(1, 0, 0), direction));
    Reject(() => BranchGeometry.ValidatePerpendicular(new RoutePoint(0, 0, 0), new RoutePoint(0, 1, 0)));
});
Check("a branch trimmed back to its tee outlet still runs through the junction point", () =>
{
    // Revit shortens the branch to the fitting. Expecting it to still start AT the junction rejected every tee.
    var junction = new RoutePoint(2000, 0, 3800); var down = new RoutePoint(0, 0, -1);
    Assert(BranchGeometry.RunsThrough(junction, junction, down));
    Assert(BranchGeometry.RunsThrough(junction, junction with { Z = 3695 }, down));
    Assert(BranchGeometry.RunsThrough(junction, junction with { X = 2000.18, Z = 3695 }, down)); // drawn 0.1° off
    Assert(BranchGeometry.RunsThrough(junction, new RoutePoint(2100, 100, 3800), new RoutePoint(5, 5, 0))); // 45° wye
    Assert(!BranchGeometry.RunsThrough(junction, junction with { X = 2025, Z = 3695 }, down)); // eccentric reducer
    Assert(!BranchGeometry.RunsThrough(junction, junction, new RoutePoint(0, 0, 0)));
    Assert(!BranchGeometry.RunsThrough(junction, junction, new RoutePoint(double.NaN, 0, 1)));
});
Check("tee draft validates first direction atomically but permits later route turns", () =>
{
    var anchor = new RoutePoint(5000, 0, 1800);
    var draft = new ViewportRouteDraft(anchor, null, 3, branchAxis: new RoutePoint(1, 0, 0));
    Assert(!draft.AwaitingAnchor && draft.ClickedCount == 1 && !draft.CanCommit);
    Reject(() => draft.Accept(anchor with { X = 7000 }));
    Reject(() => draft.Accept(anchor with { X = 3000, Y = 2000 }));
    Assert(draft.ClickedCount == 1);
    draft.Accept(anchor with { Y = 2000 });
    draft.Accept(anchor with { X = 7000, Y = 2000 });
    Assert(draft.CanCommit && draft.ClickedCount == 3);
    draft.Undo(); draft.Undo(); draft.Undo();
    Assert(draft.Anchor == anchor && draft.ClickedCount == 1 && !draft.AwaitingAnchor);
    Reject(() => draft.Accept(anchor with { X = 7000 }));
    Reject(() => new ViewportRouteDraft(anchor, null, 3, awaitingAnchor: true, branchAxis: new RoutePoint(1, 0, 0)));
});
Check("pipe branches allow exact 45-degree wyes and 90-degree tees, nothing in between", () =>
{
    var axis = new RoutePoint(0, 0, 1);
    Assert(BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(1, 0, 0), false) == 90);
    Assert(BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(0, -3, 0), true) == 90);
    Assert(BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(1, 0, 1), true) == 45);
    Assert(BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(-1, 0, 1), true) == 45);
    Assert(BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(1, 0, -1), true) == 45);
    Reject(() => BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(1, 0, 1), false));
    Reject(() => BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(1, 0, 0.5), true));
    Reject(() => BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(0, 0, 1), true));
    Reject(() => BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(0, 0, 0), true));
    Reject(() => BranchGeometry.RequestedBranchAngle(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0), true));
    Reject(() => BranchGeometry.RequestedBranchAngle(axis, new RoutePoint(double.NaN, 0, 1), true));
});
Check("branch snaps the picked point onto the exact 45/90 ray that will be created", () =>
{
    var axis = new RoutePoint(0, 0, 1); var anchor = new RoutePoint(0, 0, 0);
    var wye = BranchGeometry.SnapBranchPoint(axis, anchor, new RoutePoint(2600, 0, 3000), true);
    Assert(Math.Abs(wye.X - 3000) < 1e-6 && Math.Abs(wye.Z - 3000) < 1e-6 && wye.Y == 0);
    var tee = BranchGeometry.SnapBranchPoint(axis, anchor, new RoutePoint(3000, 0, 600), true);
    Assert(Math.Abs(tee.X - 3000) < 1e-6 && tee.Z == 0);
    var mirrored = BranchGeometry.SnapBranchPoint(axis, anchor, new RoutePoint(-3000, 0, -3000), true);
    Assert(Math.Abs(mirrored.X + 3000) < 1e-6 && Math.Abs(mirrored.Z + 3000) < 1e-6);
    var forced90 = BranchGeometry.SnapBranchPoint(axis, anchor, new RoutePoint(2600, 0, 3000), false);
    Assert(Math.Abs(forced90.X - 2600) < 1e-6 && forced90.Z == 0);
    Assert(BranchGeometry.SnapBranchPoint(axis, anchor, new RoutePoint(0, 0, 3000), true) == new RoutePoint(0, 0, 3000));
    Reject(() => BranchGeometry.SnapBranchPoint(axis, anchor, new RoutePoint(double.NaN, 0, 3000), true));
    Reject(() => BranchGeometry.SnapBranchPoint(anchor, anchor, new RoutePoint(1, 0, 0), true));
});
Check("pipe branch draft previews and accepts a 45-degree wye first segment", () =>
{
    var anchor = new RoutePoint(0, 0, 0); var axis = new RoutePoint(0, 0, 1);
    var draft = new ViewportRouteDraft(anchor, null, 3, branchAxis: axis, allow45Branch: true);
    draft.SelectPlane(ViewportPlane.XZ); draft.Toggle45();
    var wye = draft.Constrain(new RoutePoint(2600, 0, 2900));
    Assert(Math.Abs(Math.Abs(wye.X) - Math.Abs(wye.Z)) < 1e-6);
    draft.Accept(wye);
    Assert(draft.CanCommit && draft.ClickedCount == 2);
    // A source without 45° support (duct/conduit/tap) still refuses that geometry; its
    // preview instead snaps to the 90° ray, which stays valid.
    var strict = new ViewportRouteDraft(anchor, null, 3, branchAxis: axis);
    strict.SelectPlane(ViewportPlane.XZ); strict.Toggle45();
    Reject(() => strict.Accept(new RoutePoint(2750, 0, 2750)));
    var teePoint = strict.Constrain(new RoutePoint(2600, 0, 2900));
    Assert(teePoint.Z == 0 && Math.Abs(teePoint.X - 2750) < 1e-6);
    strict.Accept(teePoint);
    Assert(strict.CanCommit);
});
Check("wye pre-flight prefers learned results and never over-claims from family names", () =>
{
    var none = new JunctionContent(false, Array.Empty<string>());
    var teeOnly = new JunctionContent(true, new[] { "Tee - Generic", "Standard" });
    var wyeType = new JunctionContent(true, new[] { "Wye - Generic", "Pipe Fittings" });
    var lateral = new JunctionContent(true, new[] { "Lateral 45°", "Pipe Fittings" });
    Assert(JunctionContentAdvisor.SupportAt45(null, none) == WyeAvailability.Unavailable);
    Assert(JunctionContentAdvisor.SupportAt45(false, wyeType) == WyeAvailability.Unavailable);
    Assert(JunctionContentAdvisor.SupportAt45(true, none) == WyeAvailability.Confirmed);
    Assert(JunctionContentAdvisor.SupportAt45(null, teeOnly) == WyeAvailability.Unknown);
    Assert(JunctionContentAdvisor.SupportAt45(null, wyeType) == WyeAvailability.Likely);
    Assert(JunctionContentAdvisor.SupportAt45(null, lateral) == WyeAvailability.Likely);
    Assert(JunctionContentAdvisor.SupportAt45(null, new JunctionContent(true, new[] { "WYE" })) == WyeAvailability.Likely);
    // A name hit must never be reported as confirmed: only a real Create can do that.
    Assert(JunctionContentAdvisor.SupportAt45(null, wyeType) != WyeAvailability.Confirmed);
    Assert(JunctionContentAdvisor.FirstAngledName(wyeType) == "Wye - Generic");
    var likelyText = JunctionContentAdvisor.Describe(WyeAvailability.Likely, wyeType);
    Assert(likelyText.Contains("Wye") && likelyText.Contains("still verified"));
    Assert(JunctionContentAdvisor.Describe(WyeAvailability.Unavailable, none).Contains("90°"));
    Assert(JunctionContentAdvisor.Describe(WyeAvailability.Unknown, teeOnly).Contains("safe"));
});
Check("wye content memory is session-scoped and keyed by pipe type id", () =>
{
    WyeContentMemory.Clear();
    Assert(WyeContentMemory.Learned(42) is null);
    WyeContentMemory.Record(42, true);
    Assert(WyeContentMemory.Learned(42) is true && WyeContentMemory.Learned(43) is null);
    WyeContentMemory.Record(42, false);
    Assert(WyeContentMemory.Learned(42) is false);
    WyeContentMemory.Clear();
    Assert(WyeContentMemory.Learned(42) is null);
});
Check("finish pre-flight warns before Create when the destination type has no routing rule", () =>
{
    var none = new FittingGroupContent(0, Array.Empty<string>());
    var two = new FittingGroupContent(2, new[] { "Union - Generic", "Pipe Fittings" });
    var ok = FinishContentAdvisor.Describe(FinishNeed.EndJoin, two, two, none, strict: true);
    Assert(ok.Contains("union + elbow") && ok.Contains("still verified"));
    var missingUnion = FinishContentAdvisor.Describe(FinishNeed.EndJoin, none, two, none, strict: true);
    Assert(missingUnion.Contains("no union rule") && missingUnion.Contains("will fail"));
    Assert(FinishContentAdvisor.KnownMissing(FinishNeed.EndJoin, none, two, none, true));
    Assert(FinishContentAdvisor.KnownMissing(FinishNeed.EndJoin, none, none, none, true));
    Assert(!FinishContentAdvisor.KnownMissing(FinishNeed.EndJoin, two, two, none, true));
    // Interior tee/tap needs a junction rule; present rules are reported but still verified.
    Assert(FinishContentAdvisor.KnownMissing(FinishNeed.InteriorBranch, two, two, none, true));
    Assert(!FinishContentAdvisor.KnownMissing(FinishNeed.InteriorBranch, two, two, two, true));
    Assert(FinishContentAdvisor.Describe(FinishNeed.InteriorBranch, two, two, two, true).Contains("junction rule"));
    // Ducts/conduits make no claim from an empty rule group, and never block.
    Assert(FinishContentAdvisor.Describe(FinishNeed.EndJoin, none, none, none, strict: false).Length == 0);
    Assert(!FinishContentAdvisor.KnownMissing(FinishNeed.EndJoin, none, none, none, strict: false));
    Assert(FinishContentAdvisor.Describe(FinishNeed.EndJoin, two, two, none, strict: false).Contains("union + elbow"));
    Assert(FinishContentAdvisor.Describe(FinishNeed.EndJoin, none, two, none, strict: false).Contains("likely fail"));
    // The source side of the same question: a straight continuation needs a union, a turn needs
    // an elbow. Naming the empty group is what replaces Revit's bare "failed to insert union".
    Assert(FinishContentAdvisor.DescribeSource(two, two).Length == 0);
    Assert(FinishContentAdvisor.DescribeSource(none, two).Contains("no union rule") &&
           FinishContentAdvisor.DescribeSource(none, two).Contains("straight on will fail"));
    Assert(FinishContentAdvisor.DescribeSource(two, none).Contains("no elbow rule"));
    var unknown = new FittingGroupContent(0, Array.Empty<string>(), Known: false);
    Assert(FinishContentAdvisor.DescribeSource(unknown, unknown).Length == 0);
    Assert(FinishContentAdvisor.MissingSourceFitting(StartFittingKind.Union, "pipe", two, two) is null);
    var noUnion = FinishContentAdvisor.MissingSourceFitting(StartFittingKind.Union, "pipe", none, two);
    Assert(noUnion is not null && noUnion.Contains("no union") && noUnion.Contains("Routing Preferences → Unions"));
    Assert(noUnion!.Contains("make the first segment turn"));
    var noElbow = FinishContentAdvisor.MissingSourceFitting(StartFittingKind.Elbow, "pipe", two, none);
    Assert(noElbow is not null && noElbow.Contains("no elbow") && noElbow.Contains("extend straight on"));
    // A read that failed proves nothing, so it never blocks a connection.
    Assert(FinishContentAdvisor.MissingSourceFitting(StartFittingKind.Union, "pipe", unknown, unknown) is null);
    // The group that is present is never blocked because the other one is missing.
    Assert(FinishContentAdvisor.MissingSourceFitting(StartFittingKind.Elbow, "pipe", none, two) is null);
    Assert(FinishContentAdvisor.MissingSourceFitting(StartFittingKind.Union, "pipe", two, none) is null);
});
Check("suggestion routing connects facing ends straight and offsets with the fewest 90 elbows", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var straightEnd = new RouteTerminal(new RoutePoint(5000, 0, 0), new RoutePoint(-1, 0, 0));
    var straight = SuggestionRouting.Suggest(start, straightEnd, SuggestionStyle.Orthogonal);
    Assert(straight[0].Elbows == 0 && straight[0].Diagonals == 0);
    Assert(Math.Abs(straight[0].LengthMm - 5000) < 1e-6 && straight[0].Points.Count == 2);
    // The detour family is offered too, but only as the longer alternatives behind it.
    Assert(straight.Skip(1).All(suggestion => suggestion.Detour && suggestion.Elbows > 0));
    var offsetEnd = new RouteTerminal(new RoutePoint(5000, 0, 2000), new RoutePoint(-1, 0, 0));
    var offset = SuggestionRouting.Suggest(start, offsetEnd, SuggestionStyle.Orthogonal);
    Assert(offset.Count > 0 && offset[0].Elbows == 2 && offset[0].Diagonals == 0);
    Assert(Math.Abs(offset[0].LengthMm - 7000) < 1e-6);
    Assert(offset[0].Points[0] == start.Point && offset[0].Points[^1] == offsetEnd.Point);
});
Check("suggestion routing offers 45-degree risers that shortens the same elbow count", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var offsetEnd = new RouteTerminal(new RoutePoint(5000, 0, 2000), new RoutePoint(-1, 0, 0));
    var orthogonal = SuggestionRouting.Suggest(start, offsetEnd, SuggestionStyle.Orthogonal);
    var angled = SuggestionRouting.Suggest(start, offsetEnd, SuggestionStyle.Allow45);
    Assert(angled[0].Diagonals == 1 && angled[0].Elbows == orthogonal[0].Elbows);
    Assert(angled[0].LengthMm < orthogonal[0].LengthMm - 1000);
    // The 45 leg must move equally in the horizontal and vertical axes.
    var diagonal = angled[0].Points.Zip(angled[0].Points.Skip(1), (a, b) => (a, b))
        .First(pair => Math.Abs(pair.b.X - pair.a.X) > 1e-6 && Math.Abs(pair.b.Z - pair.a.Z) > 1e-6);
    Assert(Math.Abs(Math.Abs(diagonal.b.X - diagonal.a.X) - Math.Abs(diagonal.b.Z - diagonal.a.Z)) < 1e-6);
});
Check("suggestion routing ranks fewest elbows and shortest as different choices", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(2000, 0, 3000), new RoutePoint(1, 0, 0));
    var fewest = SuggestionRouting.Suggest(start, end, SuggestionStyle.Allow45, SuggestionRanking.FewestElbows);
    var shortest = SuggestionRouting.Suggest(start, end, SuggestionStyle.Allow45, SuggestionRanking.Shortest);
    Assert(fewest[0].Elbows == 2 && fewest[0].Diagonals == 0);
    Assert(shortest[0].Diagonals == 1 && shortest[0].Elbows == 3);
    Assert(shortest[0].LengthMm < fewest[0].LengthMm);
    Assert(SuggestionRouting.RankingLabel(SuggestionRanking.Shortest) != SuggestionRouting.RankingLabel(SuggestionRanking.FewestElbows));
});
Check("suggestion routing respects terminal approach, never reverses and rejects unusable input", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(3000, -4000, 0), new RoutePoint(0, 1, 0));
    foreach (var style in new[] { SuggestionStyle.Orthogonal, SuggestionStyle.Allow45 })
    foreach (var ranking in new[] { SuggestionRanking.FewestElbows, SuggestionRanking.Shortest })
    foreach (var suggestion in SuggestionRouting.Suggest(start, end, style, ranking))
    {
        var first = ViewportGeometry.Subtract(suggestion.Points[1], suggestion.Points[0]);
        var last = ViewportGeometry.Subtract(suggestion.Points[^1], suggestion.Points[^2]);
        var firstLength = Math.Sqrt(ViewportGeometry.Dot(first, first));
        var lastLength = Math.Sqrt(ViewportGeometry.Dot(last, last));
        Assert(ViewportGeometry.Dot(first, start.Outward) / firstLength > 1 - 1e-9);
        Assert(ViewportGeometry.Dot(last, end.Outward) / lastLength < -1 + 1e-9);
        for (var i = 2; i < suggestion.Points.Count; i++)
        {
            var before = ViewportGeometry.Subtract(suggestion.Points[i - 1], suggestion.Points[i - 2]);
            var after = ViewportGeometry.Subtract(suggestion.Points[i], suggestion.Points[i - 1]);
            var dot = ViewportGeometry.Dot(before, after) / (Math.Sqrt(ViewportGeometry.Dot(before, before)) * Math.Sqrt(ViewportGeometry.Dot(after, after)));
            Assert(dot > -1 + 1e-9);
        }
    }
    Reject(() => SuggestionRouting.Suggest(new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 1, 0)), end, SuggestionStyle.Orthogonal));
    Reject(() => SuggestionRouting.Suggest(new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(0, 0, 0)), end, SuggestionStyle.Orthogonal));
    Reject(() => SuggestionRouting.Suggest(new RouteTerminal(new RoutePoint(double.NaN, 0, 0), new RoutePoint(1, 0, 0)), end, SuggestionStyle.Orthogonal));
    Reject(() => SuggestionRouting.Suggest(start, new RouteTerminal(new RoutePoint(50, 0, 0), new RoutePoint(-1, 0, 0)), SuggestionStyle.Orthogonal));
    Reject(() => SuggestionRouting.Suggest(start, end, SuggestionStyle.Orthogonal, maxResults: 0));
    Reject(() => SuggestionRouting.Suggest(start, end, SuggestionStyle.Orthogonal, minimumSegmentMm: 0));
    Reject(() => SuggestionRouting.Suggest(start, end, SuggestionStyle.Orthogonal, detourMm: -1));
});
Check("suggestion sets combine terminal pairs, drop duplicates and skip impossible pairs", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(5000, 0, 2000), new RoutePoint(-1, 0, 0));
    var options = SuggestionSet.Build(new[] { start }, new[] { end });
    // Two 45° shapes (5828 mm) rank first, then the two distinct 90° shapes (7000 mm); every
    // deeper proposal (the detour family) comes after them.
    Assert(options.Count >= 4);
    Assert(options[0].Route.Diagonals == 1 && Math.Abs(options[0].Route.LengthMm - 5828.427) < 1);
    Assert(options.Count(option => option.Route.Diagonals == 0 && Math.Abs(option.Route.LengthMm - 7000) < 1e-6) == 2);
    Assert(options.Select(option => string.Join(";", option.Route.Points)).Distinct().Count() == options.Count);
    Assert(options.All(option => option.Label.Contains("elbow")));
    Assert(SuggestionSet.Describe(options, 2).Contains($"2/{options.Count}"));
    // A rotated connector cannot be proposed; the healthy pair still is.
    var rotated = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 1, 0));
    var mixed = SuggestionSet.Build(new[] { rotated, start }, new[] { end }, maxResults: 2);
    Assert(mixed.Count == 2 && mixed.All(option => option.StartIndex == 1));
    Reject(() => SuggestionSet.Build(Array.Empty<RouteTerminal>(), new[] { end }));
    Reject(() => SuggestionSet.Build(new[] { start }, Array.Empty<RouteTerminal>()));
    Reject(() => SuggestionSet.Build(new[] { start }, new[] { end }, maxResults: 0));
    Assert(SuggestionSet.Describe(Array.Empty<SuggestionOption>(), 1).Contains("manually"));
});
Check("suggestion ranking still exposes the fewest-elbow versus shortest trade-off", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(2000, 0, 3000), new RoutePoint(1, 0, 0));
    var fewest = SuggestionSet.Build(new[] { start }, new[] { end }, SuggestionRanking.FewestElbows);
    var shortest = SuggestionSet.Build(new[] { start }, new[] { end }, SuggestionRanking.Shortest);
    Assert(fewest[0].Route.Elbows == 2 && fewest[0].Route.Diagonals == 0);
    Assert(shortest[0].Route.Elbows == 3 && shortest[0].Route.Diagonals == 1);
    Assert(shortest[0].Route.LengthMm < fewest[0].Route.LengthMm);
});
Check("suggestion routing never proposes a bend sharper than 45 degrees", () =>
{
    var pairs = new (RouteTerminal Start, RouteTerminal End)[]
    {
        (new(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0)), new(new RoutePoint(-1000, 0, 3000), new RoutePoint(-1, 0, 0))),
        (new(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0)), new(new RoutePoint(5000, 0, 0), new RoutePoint(1, 0, 0))),
        (new(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0)), new(new RoutePoint(3000, -4000, 2000), new RoutePoint(0, 1, 0)))
    };
    foreach (var pair in pairs)
    foreach (var style in new[] { SuggestionStyle.Orthogonal, SuggestionStyle.Allow45 })
    foreach (var suggestion in SuggestionRouting.Suggest(pair.Start, pair.End, style, maxResults: 9))
        for (var i = 2; i < suggestion.Points.Count; i++)
        {
            var before = ViewportGeometry.Subtract(suggestion.Points[i - 1], suggestion.Points[i - 2]);
            var after = ViewportGeometry.Subtract(suggestion.Points[i], suggestion.Points[i - 1]);
            var dot = ViewportGeometry.Dot(before, after) / (Math.Sqrt(ViewportGeometry.Dot(before, before)) * Math.Sqrt(ViewportGeometry.Dot(after, after)));
            Assert(Math.Abs(dot) < 1e-6 || Math.Abs(dot - Math.Sqrt(0.5)) < 1e-6);   // exactly a 90° or 45° fitting
        }
});
Check("a 135-degree V bend is refused and the detour replaces it", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var behind = new RouteTerminal(new RoutePoint(-1000, 0, 3000), new RoutePoint(-1, 0, 0));
    // Directly folding back needs a 135° bend, so nothing is offered without the detour family.
    Assert(SuggestionRouting.Suggest(start, behind, SuggestionStyle.Allow45, detourMm: 0).Count == 0);
    var detour = SuggestionRouting.Suggest(start, behind, SuggestionStyle.Orthogonal, maxResults: 3);
    Assert(detour.Count > 0 && detour[0].Elbows == 4 && detour[0].Detour);
    Assert(Math.Abs(detour[0].LengthMm - 5000) < 1e-6);
    Assert(detour[0].Summary.Contains("detour"));
});
Check("same-facing ends get a dogleg instead of nothing", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var same = new RouteTerminal(new RoutePoint(5000, 0, 0), new RoutePoint(1, 0, 0));
    var options = SuggestionSet.Build(new[] { start }, new[] { same });
    Assert(options.Count > 0);
    Assert(options[0].Route.Elbows == 4 && Math.Abs(options[0].Route.LengthMm - 5800) < 1e-6);
    Assert(options[0].Route.Detour && options[0].Label.Contains("detour"));
});
Check("a requested fitting count strictly filters the proposals and exposes reachable counts", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(2000, 0, 3000), new RoutePoint(1, 0, 0));
    var two = SuggestionSet.Plan(new[] { start }, new[] { end }, targetElbows: 2);
    Assert(two.Exact && two.Options.Count > 0 && two.Options.All(option => option.Route.Elbows == 2));
    Assert(two.Note.Contains("exactly 2"));
    var three = SuggestionSet.Plan(new[] { start }, new[] { end }, targetElbows: 3);
    Assert(three.Exact && three.Options.Count > 0);
    Assert(three.Options.All(option => option.Route.Elbows == 3 && option.Route.Diagonals == 1));
    // Nothing here can use zero or one fitting, so Options is strictly empty and ReachableElbows
    // tells the UI which counts to enable versus grey out.
    var straight = SuggestionSet.Plan(new[] { start }, new[] { end }, targetElbows: 0);
    Assert(!straight.Exact && straight.Options.Count == 0 && straight.Note.Contains("no route can use exactly 0"));
    Assert(straight.ReachableElbows.Contains(2) && straight.ReachableElbows.Contains(3));
    Assert(!straight.ReachableElbows.Contains(0) && !straight.ReachableElbows.Contains(1));
    var one = SuggestionSet.Plan(new[] { start }, new[] { end }, targetElbows: 1);
    Assert(!one.Exact && one.Options.Count == 0 && !one.ReachableElbows.Contains(1));
    Reject(() => SuggestionSet.Plan(new[] { start }, new[] { end }, targetElbows: -1));
    Reject(() => SuggestionSet.Plan(new[] { start }, new[] { end }, targetElbows: 13));
});
Check("clash clearance measures segment distance and rejects crowded routes", () =>
{
    Assert(Math.Abs(RouteClearanceField.SegmentDistance(new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 0),
        new RoutePoint(0, 500, 0), new RoutePoint(1000, 500, 0)) - 500) < 1e-6);                       // parallel
    Assert(Math.Abs(RouteClearanceField.SegmentDistance(new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 0),
        new RoutePoint(500, -500, 0), new RoutePoint(500, 500, 0))) < 1e-6);                           // crossing
    Assert(Math.Abs(RouteClearanceField.SegmentDistance(new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 0),
        new RoutePoint(2000, 0, 0), new RoutePoint(2000, 0, 1000)) - 1000) < 1e-6);                     // end gap
    Assert(RouteClearanceField.SegmentDistance(new RoutePoint(0, 0, 0), new RoutePoint(0, 0, 0),
        new RoutePoint(0, 0, 0), new RoutePoint(0, 0, 0)) < 1e-9);                                      // degenerate
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(5000, 0, 2000), new RoutePoint(-1, 0, 0));
    // One 150 mm pipe crossing the obvious straight leg at x = 2500. Radius 42.5 + 75 + 50 mm
    // is the clash distance, so that leg is out and the same 2-elbow route above it survives.
    var field = new RouteClearanceField(42.5, new[] { new RouteObstacle(new RoutePoint(2500, -1000, 0), new RoutePoint(2500, 1000, 0), 75) });
    var unfiltered = SuggestionRouting.Suggest(start, end, SuggestionStyle.Orthogonal);
    Assert(!field.IsClear(unfiltered[0].Points));
    var clear = SuggestionRouting.Suggest(start, end, SuggestionStyle.Orthogonal, clearance: field);
    Assert(clear.Count > 0 && clear.All(suggestion => field.IsClear(suggestion.Points)));
    Assert(clear[0].Elbows == 2 && Math.Abs(clear[0].LengthMm - 7000) < 1e-6);
    // A route that cannot get out of its own way is never offered: a huge radius blocks all of it.
    var blocked = new RouteClearanceField(5000, new[] { new RouteObstacle(new RoutePoint(2500, -1000, 0), new RoutePoint(2500, 1000, 0), 75) });
    Assert(SuggestionRouting.Suggest(start, end, SuggestionStyle.Allow45, clearance: blocked).Count == 0);
    var plan = SuggestionSet.Plan(new[] { start }, new[] { end }, clearance: field);
    Assert(plan.Options.Count > 0 && plan.Options.All(option => field.IsClear(option.Route.Points)));
    Assert(RouteClearanceField.DefaultClearanceMm > 0);
    Reject(() => new RouteClearanceField(-1, Array.Empty<RouteObstacle>()));
    Reject(() => new RouteClearanceField(50, Array.Empty<RouteObstacle>(), clearanceMm: -1));
});
Check("fitting and equipment bodies are avoided as inflated boxes", () =>
{
    var box = new RouteObstacleBox(new RoutePoint(1000, -500, -500), new RoutePoint(2000, 500, 500));
    Assert(RouteClearanceField.SegmentHitsBox(new RoutePoint(0, 0, 0), new RoutePoint(3000, 0, 0), box.Min, box.Max));
    Assert(RouteClearanceField.SegmentHitsBox(new RoutePoint(1500, 0, 0), new RoutePoint(1500, 0, 4000), box.Min, box.Max));
    Assert(!RouteClearanceField.SegmentHitsBox(new RoutePoint(0, 2000, 0), new RoutePoint(3000, 2000, 0), box.Min, box.Max));
    Assert(!RouteClearanceField.SegmentHitsBox(new RoutePoint(0, 0, 2000), new RoutePoint(3000, 0, 2000), box.Min, box.Max));
    Assert(box.Contains(new RoutePoint(1500, 0, 0), 25) && !box.Contains(new RoutePoint(1500, 0, 900), 25));
    // A 150 mm fitting body sits on the straight leg, so that route is refused but the same
    // 2-elbow shape above it survives.
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(5000, 0, 2000), new RoutePoint(-1, 0, 0));
    var field = new RouteClearanceField(42.5, Array.Empty<RouteObstacle>(), RouteClearanceField.DefaultClearanceMm,
        new[] { box });
    Assert(field.Count == 1);
    var unfiltered = SuggestionRouting.Suggest(start, end, SuggestionStyle.Orthogonal);
    Assert(!field.IsClear(unfiltered[0].Points));
    var clear = SuggestionRouting.Suggest(start, end, SuggestionStyle.Orthogonal, clearance: field);
    Assert(clear.Count > 0 && clear.All(suggestion => field.IsClear(suggestion.Points)));
    // The fitting the route is joining is not an obstacle to itself.
    var terminal = new RouteTerminal(new RoutePoint(1500, 0, 0), new RoutePoint(1, 0, 0));
    Assert(RouteClearanceField.ExcludingBoxesAt(new[] { box }, new[] { terminal.Point }).Count == 0);
    Assert(RouteClearanceField.ExcludingBoxesAt(new[] { box }, new[] { new RoutePoint(1500, 0, 4000) }).Count == 1);
    // Insulation is folded into the run radius: 300 mm clear of a bare 150 mm pipe is fine,
    // 300 mm clear of the same pipe wrapped in 300 mm of insulation is not.
    var passing = new[] { new RoutePoint(300, -1000, 0), new RoutePoint(300, 1000, 0) };
    var obstacle = new RouteObstacle(new RoutePoint(0, -1000, 0), new RoutePoint(0, 1000, 0), 75);
    var bare = new RouteClearanceField(42.5, new[] { obstacle });
    var insulated = new RouteClearanceField(42.5, new[] { new RouteObstacle(obstacle.Start, obstacle.End, 75 + 300) });
    Assert(bare.IsClear(passing) && !insulated.IsClear(passing));
});
Check("a bend needs straight scaled to the run size, not a fixed 100 mm", () =>
{
    Assert(SuggestionFitRoom.MinimumLegMm(false, 100, 0, 0) == 200);
    Assert(SuggestionFitRoom.MinimumLegMm(false, 300, 0, 0) == 600);
    Assert(SuggestionFitRoom.MinimumLegMm(true, 100, 400, 200) == 800);          // duct: widest side
    Assert(SuggestionFitRoom.MinimumLegMm(false, 20, 0, 0) == SuggestionFitRoom.FloorMm);
    Assert(SuggestionFitRoom.MinimumLegMm(false, 0, 0, 0) == SuggestionFitRoom.FloorMm);
    Assert(SuggestionFitRoom.MinimumLegMm(false, double.NaN, 0, 0) == SuggestionFitRoom.FloorMm);
    // The legs really do come from that number: a Ø300 run leaves 600 mm, not 100 mm.
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(5000, 0, 2000), new RoutePoint(-1, 0, 0));
    var plan = SuggestionSet.Plan(new[] { start }, new[] { end }, minimumSegmentMm: 600);
    Assert(plan.Options.Count > 0);
    foreach (var option in plan.Options)
    {
        var first = RouteGeometry.Distance(option.Route.Points[0], option.Route.Points[1]);
        var last = RouteGeometry.Distance(option.Route.Points[^2], option.Route.Points[^1]);
        Assert(first >= 600 - 1e-6 && last >= 600 - 1e-6);
    }
    // The sideways detour leg scales with the size as well, instead of staying at 300 mm.
    var sameFacing = new RouteTerminal(new RoutePoint(5000, 0, 0), new RoutePoint(1, 0, 0));
    var big = SuggestionRouting.Suggest(start, sameFacing, SuggestionStyle.Orthogonal, minimumSegmentMm: 600);
    Assert(big.Count > 0 && big[0].Elbows == 4 && Math.Abs(big[0].LengthMm - 7400) < 1e-6);
    foreach (var suggestion in big)
        for (var i = 1; i < suggestion.Points.Count; i++)
            Assert(RouteGeometry.Distance(suggestion.Points[i - 1], suggestion.Points[i]) >= 600 - 1e-6);
    // Points closer than one leg are refused (no proposal) instead of an unbuildable route.
    var tooClose = SuggestionSet.Plan(new[] { start },
        new[] { new RouteTerminal(new RoutePoint(400, 0, 0), new RoutePoint(-1, 0, 0)) }, minimumSegmentMm: 600);
    Assert(tooClose.Options.Count == 0);
});
Check("the bend mode keeps 45, 90 or both and nothing else", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(5000, 0, 2000), new RoutePoint(-1, 0, 0));
    var both = SuggestionSet.Plan(new[] { start }, new[] { end });
    Assert(both.Options.Any(option => option.Route.Diagonals > 0));
    Assert(both.Options.Any(option => option.Route.Diagonals == 0));
    var only90 = SuggestionSet.Plan(new[] { start }, new[] { end }, bends: SuggestionBends.Only90);
    Assert(only90.Options.Count > 0);
    Assert(only90.Options.All(option => option.Route.FortyFives == 0 && option.Route.Nineties == option.Route.Elbows));
    Assert(only90.Options.All(option => option.Style == SuggestionStyle.Orthogonal));
    // Every bend on this pair can be a 45° riser, so 45-only has something to offer here.
    var only45 = SuggestionSet.Plan(new[] { start }, new[] { end }, bends: SuggestionBends.Only45);
    Assert(only45.Options.Count > 0);
    Assert(only45.Options.All(option => option.Route.Nineties == 0 && option.Route.FortyFives == option.Route.Elbows));
    Assert(only45.Options.All(option => option.Style == SuggestionStyle.Allow45));
    Assert(only45.Options[0].Route.Elbows == 2 && Math.Abs(only45.Options[0].Route.LengthMm - 5828.427) < 1);
    // A right-angle pair is reachable with 45° elbows only via both an XY 45° diagonal and a
    // chamfered corner (two 45° elbows and a short diagonal), so "45° only" uses strictly 45° bends.
    var tee = new RouteTerminal(new RoutePoint(3000, -4000, 0), new RoutePoint(0, 1, 0));
    var cut45 = SuggestionSet.Plan(new[] { start }, new[] { tee }, bends: SuggestionBends.Only45);
    Assert(cut45.Options.Count >= 2);
    Assert(cut45.Options.All(option => option.Route.Nineties == 0 && option.Route.FortyFives == option.Route.Elbows));
    Assert(cut45.Options.All(option => option.Route.Diagonals >= 1));
    Assert(cut45.Options[0].Route.Elbows == 2 && Math.Abs(cut45.Options[0].Route.LengthMm - 5301.219) < 1);
    var chamfered = cut45.Options.First(option => Math.Abs(option.Route.LengthMm - 6941.421) < 1);
    var cutPoints = chamfered.Route.Points;
    Assert(cutPoints.Count == 4 && chamfered.Route.Elbows == 2);
    Assert(Math.Abs(cutPoints[1].X - 2900) < 1e-6 && Math.Abs(cutPoints[1].Y) < 1e-6);
    Assert(Math.Abs(cutPoints[2].X - 3000) < 1e-6 && Math.Abs(cutPoints[2].Y + 100) < 1e-6);
    var rightAngles = SuggestionSet.Plan(new[] { start }, new[] { tee }, bends: SuggestionBends.Only90);
    Assert(rightAngles.Options.Count > 0);
    // Fewer fittings, and strictly 90°: 45° only needs two 45° elbows to turn one 90° corner.
    Assert(rightAngles.Options[0].Route.Elbows == 1 && cut45.Options[0].Route.Elbows == 2);
    Assert(rightAngles.Options.All(option => option.Route.FortyFives == 0 && option.Route.Nineties == option.Route.Elbows));
    Assert(SuggestionRouting.BendsLabel(SuggestionBends.Only45) == "45° only");
    Assert(SuggestionRouting.BendsLabel(SuggestionBends.Both) != SuggestionRouting.BendsLabel(SuggestionBends.Only90));
});
Check("1-elbow and 45-degree-only routes are found across diagonal runs, wyes and open ends", () =>
{
    // 1) A 45° run meeting an axis-aligned run needs exactly one 45° elbow.
    var diagStart = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 1, 0));
    var northEnd = new RouteTerminal(new RoutePoint(1000, 3000, 0), new RoutePoint(0, -1, 0));
    var one45 = SuggestionSet.Plan(new[] { diagStart }, new[] { northEnd }, targetElbows: 1, bends: SuggestionBends.Only45);
    Assert(one45.Exact && one45.Options.Count > 0 && one45.ReachableElbows.Contains(1));
    Assert(one45.Options[0].Route.Elbows == 1 && one45.Options[0].Route.FortyFives == 1 && one45.Options[0].Route.Nineties == 0);
    Assert(Math.Abs(one45.Options[0].Route.Points[1].X - 1000) < 1e-6 && Math.Abs(one45.Options[0].Route.Points[1].Y - 1000) < 1e-6);
    var rejected90 = SuggestionSet.Plan(new[] { diagStart }, new[] { northEnd }, bends: SuggestionBends.Only90);
    Assert(rejected90.Options.Count == 0 && rejected90.ReachableElbows.Count == 0);

    // 2) A pipe middle branch with 45° wye candidates reaches a parallel offset end using 1 × 45° elbow.
    var mainAxis = new RoutePoint(1, 0, 0);
    var branchOrigin = new RoutePoint(0, 0, 0);
    var middleStarts = BranchGeometry.PerpendicularDirections(mainAxis)
        .Select(d => new RouteTerminal(branchOrigin, d))
        .Concat(BranchGeometry.WyeDirections(mainAxis).Select(d => new RouteTerminal(branchOrigin, d, Is45Branch: true)))
        .ToList();
    var parallelEnd = new RouteTerminal(new RoutePoint(2000, 1000, 0), new RoutePoint(-1, 0, 0));
    var wyeOne = SuggestionSet.Plan(middleStarts, new[] { parallelEnd }, targetElbows: 1, bends: SuggestionBends.Only45);
    Assert(wyeOne.Exact && wyeOne.Options.Count > 0 && wyeOne.ReachableElbows.Contains(1));
    Assert(wyeOne.Options.All(o => middleStarts[o.StartIndex].Is45Branch && o.Route.Elbows == 1 && o.Route.FortyFives == 1 && o.Route.Nineties == 0));
    // In 90°-only mode, every 45° wye terminal and every 45° elbow is strictly excluded.
    var middleOnly90 = SuggestionSet.Plan(middleStarts, new[] { parallelEnd }, bends: SuggestionBends.Only90);
    Assert(middleOnly90.Options.Count > 0);
    Assert(middleOnly90.Options.All(o => !middleStarts[o.StartIndex].Is45Branch && o.Route.FortyFives == 0 && o.Route.Nineties == o.Route.Elbows));
    Assert(!middleOnly90.ReachableElbows.Contains(0));

    // 3) An open end that can seat an elbow directly (`AllowTurnAtTerminal`) unlocks 1-elbow turns,
    //    counted honestly in Elbows/FortyFives/Nineties and strictly filtered by bend mode.
    var openStart = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0), AllowTurnAtTerminal: true);
    var inlineSideEnd = new RouteTerminal(new RoutePoint(0, 1500, 0), new RoutePoint(0, -1, 0));
    var open90 = SuggestionSet.Plan(new[] { openStart }, new[] { inlineSideEnd }, targetElbows: 1, bends: SuggestionBends.Only90);
    Assert(open90.Exact && open90.Options.Count == 1 && open90.Options[0].Route.Nineties == 1 && open90.Options[0].Route.FortyFives == 0);
    var open45 = SuggestionSet.Plan(new[] { openStart }, new[] { inlineSideEnd }, targetElbows: 1, bends: SuggestionBends.Only45);
    Assert(!open45.Exact && open45.Options.Count == 0 && !open45.ReachableElbows.Contains(1));
});
Check("the leads leave room for the fitting the route joins", () =>
{
    var start = new RouteTerminal(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0));
    var end = new RouteTerminal(new RoutePoint(5000, 0, 2000), new RoutePoint(-1, 0, 0));
    foreach (var option in SuggestionSet.Plan(new[] { start }, new[] { end }, minimumSegmentMm: 200,
                 startLeadMm: 400, endLeadMm: 400).Options)
    {
        var first = RouteGeometry.Distance(option.Route.Points[0], option.Route.Points[1]);
        var last = RouteGeometry.Distance(option.Route.Points[^2], option.Route.Points[^1]);
        Assert(first >= 400 - 1e-6 && last >= 400 - 1e-6);
    }
    foreach (var option in SuggestionSet.Plan(new[] { start }, new[] { end }, minimumSegmentMm: 200,
                 bends: SuggestionBends.Only45, startLeadMm: 400, endLeadMm: 400).Options)
    {
        var first = RouteGeometry.Distance(option.Route.Points[0], option.Route.Points[1]);
        var last = RouteGeometry.Distance(option.Route.Points[^2], option.Route.Points[^1]);
        Assert(first >= 400 - 1e-6 && last >= 400 - 1e-6);
        Assert(option.Route.Nineties == 0);
    }
    // Zero still means "one minimum leg", so the old callers keep their geometry.
    Assert(SuggestionSet.Plan(new[] { start }, new[] { end }, minimumSegmentMm: 200).Options.Count > 0);
});

Check("a straight first leg lengthens the run instead of adding a fitting", () =>
{
    var staysPut = new RoutePoint(1000, 2000, 3000);
    var openEnd = new RoutePoint(4000, 2000, 3000);          // 3000 mm along +X
    var target = new RoutePoint(5500, 2000, 3000);           // the route's own first point
    var longer = RunExtension.Validate(staysPut, openEnd, target);
    Assert(Math.Abs(longer.OldLengthMm - 3000) < 1e-9 && Math.Abs(longer.NewLengthMm - 4500) < 1e-9);
    Assert(RunExtension.SameAxis(staysPut, openEnd, staysPut, target));
    // A sloped run lengthens along its own slope instead of being squared off.
    var slopedFix = new RoutePoint(0, 0, 0);
    var slopedOpen = new RoutePoint(300, 400, 0);            // 500 mm, 3-4-5
    var sloped = RunExtension.Validate(slopedFix, slopedOpen, new RoutePoint(600, 800, 0));
    Assert(Math.Abs(sloped.NewLengthMm - 1000) < 1e-9);
    Assert(RunExtension.SameAxis(slopedFix, slopedOpen, slopedFix, new RoutePoint(600, 800, 0)));
    // Refusals: a turn is an elbow and not a lengthening, no length change, and too short to exist.
    void Refuse(Action action) { try { action(); Assert(false); } catch (ArgumentException) { } }
    Refuse(() => RunExtension.Validate(staysPut, openEnd, new RoutePoint(4000, 2000, 3300)));
    Refuse(() => RunExtension.Validate(staysPut, openEnd, new RoutePoint(3000, 2000, 3000)));
    Refuse(() => RunExtension.Validate(staysPut, openEnd, openEnd));
    Refuse(() => RunExtension.Validate(staysPut, openEnd, new RoutePoint(1050, 2000, 3000), minimumLengthMm: 100));
    Refuse(() => RunExtension.Validate(staysPut, staysPut, target));
    // A short run may still be lengthened as long as the result clears the minimum.
    Assert(Math.Abs(RunExtension.Validate(new RoutePoint(0, 0, 0), new RoutePoint(30, 0, 0),
        new RoutePoint(260, 0, 0), minimumLengthMm: 100).NewLengthMm - 260) < 1e-9);
    // A rotated result is not the same run.
    Assert(!RunExtension.SameAxis(staysPut, openEnd, staysPut, new RoutePoint(4000, 2000, 3300)));
});

Check("adopting a suggested route is atomic and keeps the draft anchor", () =>
{
    var anchor = new RoutePoint(0, 0, 0);
    var draft = new ViewportRouteDraft(anchor, null, 3, branchAxis: new RoutePoint(0, 0, 1), allow45Branch: true);
    var route = new[]
    {
        anchor, new RoutePoint(1400, 0, 1400), new RoutePoint(3000, 0, 1400), new RoutePoint(3000, 0, 400)
    };
    draft.Replace(route);
    Assert(draft.ClickedCount == 4 && draft.CanCommit && draft.Points.SequenceEqual(route));
    var accepted = draft.Points.ToArray();
    Reject(() => draft.Replace(new[] { anchor, new RoutePoint(1000, 0, 400) }));      // 68° is not a wye/tee
    Assert(draft.Points.SequenceEqual(accepted));
    Reject(() => draft.Replace(new[] { new RoutePoint(10, 0, 0), new RoutePoint(10, 0, 2000) })); // wrong anchor
    Reject(() => draft.Replace(new[] { anchor }));
    Reject(() => draft.Replace(Array.Empty<RoutePoint>()));
    Assert(draft.Points.SequenceEqual(accepted));
});
Check("duct end direction supports straight, 45 and 90-degree turns, not reverse/arbitrary starts", () =>
{
    var outward = new RoutePoint(1, 0, 0);
    Assert(DuctGeometry.ValidateEndDirection(outward, new RoutePoint(2000, 0, 0)) == StartFittingKind.Union);
    foreach (var turn in new[] { new RoutePoint(0, 2000, 0), new RoutePoint(0, -2000, 0), new RoutePoint(0, 0, 2000) })
        Assert(DuctGeometry.ValidateEndDirection(outward, turn) == StartFittingKind.Elbow);
    Reject(() => DuctGeometry.ValidateEndDirection(outward, new RoutePoint(-2000, 0, 0)));
    Assert(DuctGeometry.ValidateEndDirection(outward, new RoutePoint(2000, 2000, 0)) == StartFittingKind.Elbow);
    Assert(DuctGeometry.ValidateEndDirection(outward, new RoutePoint(2000, 0, -2000)) == StartFittingKind.Elbow);
    Reject(() => DuctGeometry.ValidateEndDirection(outward, new RoutePoint(2000, 1000, 0)));
    Reject(() => DuctGeometry.ValidateEndDirection(outward, new RoutePoint(-2000, 2000, 0)));
    Reject(() => DuctGeometry.ValidateEndDirection(outward, new RoutePoint(0, 0, 0)));
});
Check("rectangular duct width follows horizontal bends and vertical risers without a width-height swap", () =>
{
    var x = new RoutePoint(1, 0, 0); var y = new RoutePoint(0, 1, 0); var z = new RoutePoint(0, 0, 1);
    Assert(RouteGeometry.Distance(DuctGeometry.TransportWidth(y, x, x), y) < 1e-10);
    Assert(RouteGeometry.Distance(DuctGeometry.TransportWidth(y, x, y), new RoutePoint(-1, 0, 0)) < 1e-10);
    Assert(RouteGeometry.Distance(DuctGeometry.TransportWidth(y, x, z), y) < 1e-10);
    Assert(RouteGeometry.Distance(DuctGeometry.TransportWidth(z, x, z), new RoutePoint(-1, 0, 0)) < 1e-10);
    var rolled = new RoutePoint(0, Math.Sqrt(0.75), 0.5);
    Assert(RouteGeometry.Distance(DuctGeometry.TransportWidth(rolled, x, y), new RoutePoint(-Math.Sqrt(0.75), 0, 0.5)) < 1e-10);
    Assert(RouteGeometry.Distance(DuctGeometry.TransportWidth(y, x, new RoutePoint(-1, 0, 0)), y) < 1e-10);
});
Check("duct frame transport remains unit/perpendicular and reverses on oblique bends", () =>
{
    var a = new RoutePoint(1, 1, 0); var b = new RoutePoint(0, 1, 1); var width = new RoutePoint(0, 0, 1);
    var transported = DuctGeometry.TransportWidth(width, a, b);
    Assert(Math.Abs(ViewportGeometry.Dot(transported, transported) - 1) < 1e-10);
    Assert(Math.Abs(ViewportGeometry.Dot(transported, b)) < 1e-10);
    Assert(RouteGeometry.Distance(DuctGeometry.TransportWidth(transported, b, a), width) < 1e-10);
    Reject(() => DuctGeometry.TransportWidth(new RoutePoint(1, 0, 0), new RoutePoint(1, 0, 0), b));
    Reject(() => DuctGeometry.TransportWidth(width, new RoutePoint(0, 0, 0), b));
    Reject(() => DuctGeometry.TransportWidth(width with { Z = double.NaN }, a, b));
});
Check("duct roll angles have the right handedness and preserve half-turn symmetry", () =>
{
    var x = new RoutePoint(1, 0, 0); var y = new RoutePoint(0, 1, 0); var z = new RoutePoint(0, 0, 1);
    Assert(Math.Abs(DuctGeometry.RollAngle(x, y, z) - Math.PI / 2) < 1e-10);
    Assert(Math.Abs(DuctGeometry.RollAngle(y, x, z) + Math.PI / 2) < 1e-10);
    Assert(Math.Abs(DuctGeometry.RollAngle(y, new RoutePoint(0, -1, 0), z)) < 1e-10);
    Assert(Math.Abs(DuctGeometry.RollAngle(new RoutePoint(Math.Sqrt(0.5), Math.Sqrt(0.5), 0), y, z) - Math.PI / 4) < 1e-10);
    Reject(() => DuctGeometry.RollAngle(z, y, z));
});
Check("destination snap finds perpendicular centreline finishes above, below and on both sides", () =>
{
    var a = new RoutePoint(0, 0, 0); var b = new RoutePoint(10000, 0, 0);
    foreach (var anchor in new[] { new RoutePoint(5000, 2000, 0), new RoutePoint(5000, -2000, 0), new RoutePoint(5000, 0, 2000), new RoutePoint(5000, 0, -2000) })
    {
        var foot = DestinationGeometry.PerpendicularFoot(a, b, anchor, new RoutePoint(5010, 0, 0), 500, 20);
        Assert(RouteGeometry.Distance(foot, new RoutePoint(5000, 0, 0)) < 1e-8);
    }
});
Check("destination snaps respect reversed, vertical and oblique main directions", () =>
{
    var vertical = DestinationGeometry.PerpendicularFoot(new RoutePoint(0, 0, 10000), new RoutePoint(0, 0, 0),
        new RoutePoint(2000, 0, 4000), new RoutePoint(0, 0, 4000), 500, 10);
    Assert(RouteGeometry.Distance(vertical, new RoutePoint(0, 0, 4000)) < 1e-8);
    var oblique = DestinationGeometry.PerpendicularFoot(new RoutePoint(10000, 10000, 0), new RoutePoint(0, 0, 0),
        new RoutePoint(6000, 4000, 0), new RoutePoint(5000, 5000, 0), 500, 10);
    Assert(RouteGeometry.Distance(oblique, new RoutePoint(5000, 5000, 0)) < 1e-8);
});
Check("destination snap refuses hidden relocation, short mains and near-end or inline branches", () =>
{
    var a = new RoutePoint(0, 0, 0); var b = new RoutePoint(10000, 0, 0);
    Reject(() => DestinationGeometry.PerpendicularFoot(a, b, new RoutePoint(5000, 2000, 0), new RoutePoint(6000, 0, 0), 500, 20));
    Reject(() => DestinationGeometry.PerpendicularFoot(a, b, new RoutePoint(100, 2000, 0), new RoutePoint(100, 0, 0), 500, 20));
    Reject(() => DestinationGeometry.PerpendicularFoot(a, b, new RoutePoint(9900, 2000, 0), new RoutePoint(9900, 0, 0), 500, 20));
    Reject(() => DestinationGeometry.PerpendicularFoot(a, b, new RoutePoint(5000, 0, 0), new RoutePoint(5000, 0, 0), 500, 20));
    Reject(() => DestinationGeometry.PerpendicularFoot(a, new RoutePoint(1000, 0, 0), new RoutePoint(500, 2000, 0), new RoutePoint(500, 0, 0), 500, 20));
});
Check("destination snap rejects non-finite and invalid tolerances", () =>
{
    var a = new RoutePoint(0, 0, 0); var b = new RoutePoint(10000, 0, 0); var anchor = new RoutePoint(5000, 2000, 0); var pick = new RoutePoint(5000, 0, 0);
    Reject(() => DestinationGeometry.PerpendicularFoot(a, b, anchor, pick, -1, 20));
    Reject(() => DestinationGeometry.PerpendicularFoot(a, b, anchor, pick, 500, 0));
    Reject(() => DestinationGeometry.PerpendicularFoot(a, b, anchor, pick, 500, double.NaN));
    Reject(() => DestinationGeometry.PerpendicularFoot(a, b, anchor with { X = double.NaN }, pick, 500, 20));
    Reject(() => DestinationGeometry.PerpendicularFoot(a, b, anchor, pick with { Z = double.PositiveInfinity }, 500, 20));
});
Check("exact destination finishes bypass grid without moving earlier points; point undo restores draft", () =>
{
    var draft = new ViewportRouteDraft(new RoutePoint(0, 0, 0), null, 3);
    draft.Accept(new RoutePoint(1000, 0, 0));
    var finish = new RoutePoint(1000, 1234.56, 2000);
    draft.Accept(finish);
    Assert(draft.CanCommit && draft.Points.Count == 3 && draft.Anchor == finish);
    Assert(draft.Points[0] == new RoutePoint(0, 0, 0) && draft.Points[1] == new RoutePoint(1000, 0, 0));
    draft.Undo();
    Assert(draft.Points.Count == 2 && draft.Anchor == new RoutePoint(1000, 0, 0));
    draft.Accept(new RoutePoint(1000, -2000, 0));
    Assert(draft.Points.Count == 3);
});
Check("conduit split plans preserve exact outer points and the shared junction", () =>
{
    foreach (var (start, end, junction) in new[] {
        (new RoutePoint(0, 0, 0), new RoutePoint(10000, 0, 0), new RoutePoint(4000.123, 0, 0)),
        (new RoutePoint(0, 0, 10000), new RoutePoint(0, 0, 0), new RoutePoint(0, 0, 4000)),
        (new RoutePoint(10000, 10000, 0), new RoutePoint(0, 0, 0), new RoutePoint(6000, 6000, 0)) })
    {
        var split = ConduitGeometry.PlanSplit(start, end, junction, 100);
        Assert(split.OuterStart == start && split.OuterEnd == end && split.Junction == junction);
        Assert(Math.Abs(RouteGeometry.Distance(start, junction) + RouteGeometry.Distance(junction, end) - RouteGeometry.Distance(start, end)) < 1e-7);
    }
});
Check("conduit split plans reject off-line, near-end, short and non-finite input", () =>
{
    var start = new RoutePoint(0, 0, 0); var end = new RoutePoint(10000, 0, 0);
    foreach (var bad in new[] { new RoutePoint(0, 0, 0), new RoutePoint(50, 0, 0), new RoutePoint(9950, 0, 0),
        new RoutePoint(11000, 0, 0), new RoutePoint(5000, 1, 0), new RoutePoint(double.NaN, 0, 0) })
        Reject(() => ConduitGeometry.PlanSplit(start, end, bad, 100));
    Reject(() => ConduitGeometry.PlanSplit(start, new RoutePoint(200, 0, 0), new RoutePoint(100, 0, 0), 100));
    Reject(() => ConduitGeometry.PlanSplit(start, end, new RoutePoint(5000, 0, 0), 0));
    Reject(() => ConduitGeometry.PlanSplit(start, end, new RoutePoint(5000, 0, 0), double.PositiveInfinity));
});
Check("pipe taps accept equal and smaller branches without resizing the main", () =>
{
    PipeTapGeometry.ValidateBranchSize(100, 100);
    PipeTapGeometry.ValidateBranchSize(100, 25);
    PipeTapGeometry.ValidateBranchSize(150.25, 32.5);
});
Check("pipe taps reject oversized, nonpositive and non-finite diameters", () =>
{
    foreach (var (main, branch) in new[] { (100d, 101d), (100d, 0d), (100d, -25d), (0d, 25d),
        (-100d, 25d), (double.NaN, 25d), (100d, double.NaN), (100d, double.PositiveInfinity), (double.PositiveInfinity, 25d) })
        Reject(() => PipeTapGeometry.ValidateBranchSize(main, branch));
});
Check("nearby guide world-to-screen projection matches orthographic viewport corners and centre", () =>
{
    var bounds = new ScreenBounds(100, 200, 1100, 700);
    var right = new RoutePoint(1, 0, 0); var up = new RoutePoint(0, 1, 0);
    var lower = new RoutePoint(-1000, -500, 250); var upper = new RoutePoint(1000, 500, 250);
    Assert(NearbySnapGeometry.TryToScreen(lower, bounds, lower, upper, right, up, out var a) && a == new ScreenPosition(100, 700));
    Assert(NearbySnapGeometry.TryToScreen(upper, bounds, lower, upper, right, up, out var b) && b == new ScreenPosition(1100, 200));
    Assert(NearbySnapGeometry.TryToScreen(new RoutePoint(0, 0, 9000), bounds, lower, upper, right, up, out var c) && c == new ScreenPosition(600, 450));
    Assert(!NearbySnapGeometry.TryToScreen(lower, new ScreenBounds(0, 0, 0, 1), lower, upper, right, up, out _));
    Assert(!NearbySnapGeometry.TryToScreen(lower with { X = double.NaN }, bounds, lower, upper, right, up, out _));
});
Check("nearby screen projection round-trips a rotated orthographic working plane", () =>
{
    var root = Math.Sqrt(0.5);
    var right = new RoutePoint(root, root, 0); var up = new RoutePoint(0, 0, 1); var direction = new RoutePoint(root, -root, 0);
    var lower = new RoutePoint(-1000 * root, -1000 * root, -500); var upper = new RoutePoint(1000 * root, 1000 * root, 500);
    var bounds = new ScreenBounds(50, 70, 850, 470); var original = new ScreenPosition(650, 170);
    Assert(ViewportGeometry.TryProject(original, bounds, lower, upper, right, up, direction, new RoutePoint(0, 0, 0), ViewportPlane.VerticalNE, out var point, out _));
    Assert(NearbySnapGeometry.TryToScreen(point, bounds, lower, upper, right, up, out var projected));
    Assert(NearbySnapGeometry.PixelDistance(original, projected) < 1e-7);
});
Check("nearby guide reach is actual 3D proximity, not just projected overlap", () =>
{
    var cursor = new RoutePoint(0, 0, 0);
    Assert(NearbySnapGeometry.WithinReach(cursor, new RoutePoint(300, 400, 0), 500));
    Assert(!NearbySnapGeometry.WithinReach(cursor, new RoutePoint(300, 400, 1), 500));
    Assert(!NearbySnapGeometry.WithinReach(cursor, new RoutePoint(0, 0, 5000), 500));
    Assert(!NearbySnapGeometry.WithinReach(cursor, new RoutePoint(double.NaN, 0, 0), 500));
    Assert(!NearbySnapGeometry.WithinReach(cursor, cursor, 0));
    Assert(!NearbySnapGeometry.WithinReach(cursor, cursor, double.PositiveInfinity));
});
Check("broken-line guides have real gaps, finite segments and bounded drawing cost", () =>
{
    var start = new RoutePoint(0, 0, 0); var end = new RoutePoint(1000, 0, 0);
    var dashes = NearbySnapGeometry.Dashed(start, end, 100, PreviewInk.Nearby);
    Assert(dashes.Count == 5 && dashes[0].A == start && dashes[0].B == new RoutePoint(100, 0, 0));
    for (var i = 1; i < dashes.Count; i++) Assert(dashes[i].A.X > dashes[i - 1].B.X);
    Assert(dashes.All(d => d.Ink == PreviewInk.Nearby));
    Assert(NearbySnapGeometry.Dashed(start, new RoutePoint(1000000, 0, 0), 1, PreviewInk.NearbyBlocked).Count == 80);
    Assert(NearbySnapGeometry.Dashed(start, start, 100, PreviewInk.Nearby).Count == 0);
    Reject(() => NearbySnapGeometry.Dashed(start, end, 0, PreviewInk.Nearby));
    Reject(() => NearbySnapGeometry.Dashed(start, end with { Z = double.NaN }, 100, PreviewInk.Nearby));
});
Check("3D labels show only actual 3D length in invariant millimetres", () =>
{
    var previous = CultureInfo.CurrentCulture;
    try
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        var label = new AnnotationMeasure(new(0, 0, 1200), new(300, 400, 1200), 12.5);
        Assert(label.Anchor == new RoutePoint(150, 200, 1200));
        Assert(label.Text == "500 MM" && !label.Text.Contains('\n'));
        var slope = label with { End = new(300, 0, 1600) };
        Assert(slope.Text == "500 MM");
        Assert((label with { End = new(500.5, 0, 1200) }).Text == "500.5 MM");
    }
    finally { CultureInfo.CurrentCulture = previous; }
});
Check("3D length labels keep a solid element-parallel baseline and camera-facing text without leaders", () =>
{
    var label = new AnnotationMeasure(new(0, 0, 0), new(100, 0, 0), 12.5);
    var front = new AnnotationCamera(new(0, 0, 1000), new(1, 0, 0), new(0, 1, 0), 2000, 2000, 0, 0, 1);
    var orbit = front with { Eye = new(1000, 0, 0), Right = new(0, 1, 0), Up = new(0, 0, 1) };
    var a = AnnotationGeometry.Build(new[] { label }, front);
    var b = AnnotationGeometry.Build(new[] { label }, orbit);
    Assert(a.Count > 1 && b.Count == a.Count);
    // One complete baseline, offset only by pipe radius + six screen pixels.
    Assert(a[0].A == new RoutePoint(0, 18.5, 0) && a[0].B == new RoutePoint(100, 18.5, 0));
    Assert(ViewportGeometry.Subtract(a[0].B, a[0].A) == ViewportGeometry.Subtract(label.End, label.Start));
    Assert(a[0] == b[0]); // front normal and end-on fallback can both be world Y
    Assert(a[1].A != b[1].A); // text, unlike that coincident baseline, rotates
    var side = front with { Eye = new(0, 1000, 0), Up = new(0, 0, 1) };
    var c = AnnotationGeometry.Build(new[] { label }, side);
    Assert(c[0].A == new RoutePoint(0, 0, 18.5) && c[0].B == new RoutePoint(100, 0, 18.5));
    Assert(a.Skip(1).All(l => l.A.Z == label.Anchor.Z && l.B.Z == label.Anchor.Z));
    Assert(b.Skip(1).All(l => l.A.X == label.Anchor.X && l.B.X == label.Anchor.X));
    Assert(c.Skip(1).All(l => l.A.Y == label.Anchor.Y && l.B.Y == label.Anchor.Y));
    // Continuous vector font: 1=3, each 0=4, each M=4 strokes. Nothing extra:
    // one baseline + the glyph strokes for "100 MM"; no leaders/extensions/ticks.
    Assert(a.Count == 1 + 3 + 4 + 4 + 4 + 4);
    Assert(a[0].Ink == PreviewInk.Dimension && a.Skip(1).All(l => l.Ink == PreviewInk.DimensionText));
    var draft = AnnotationGeometry.Build(new[] { label with { Draft = true } }, front);
    Assert(draft[0].Ink == PreviewInk.DimensionDraft && draft.Skip(1).All(l => l.Ink == PreviewInk.DimensionDraftText));
});
Check("3D dimension text palette preserves default colors and offers unique live/saved custom colors", () =>
{
    Assert(AnnotationColors.Resolve(AnnotationTextColor.Default) == new AnnotationRgb(230, 240, 255));
    Assert(AnnotationColors.Resolve(AnnotationTextColor.Default, true) == new AnnotationRgb(255, 219, 135));
    Assert(AnnotationColors.Resolve(AnnotationTextColor.Black) == new AnnotationRgb(0, 0, 0));
    Assert(AnnotationColors.Resolve(AnnotationTextColor.White) == new AnnotationRgb(255, 255, 255));
    Assert(AnnotationColors.All.Count == 10 && AnnotationColors.All.Distinct().Count() == 10);
    Assert(AnnotationColors.All.Select(c => AnnotationColors.Label(c)).Distinct().Count() == 10);
    Assert(AnnotationColors.All.Select(c => AnnotationColors.Resolve(c)).Distinct().Count() == 10);
    foreach (var color in AnnotationColors.All.Where(c => c != AnnotationTextColor.Default))
        Assert(AnnotationColors.Resolve(color) == AnnotationColors.Resolve(color, true));
    Reject(() => AnnotationColors.Resolve((AnnotationTextColor)999));
    Reject(() => AnnotationColors.Label((AnnotationTextColor)(-1)));
});
Check("3D label text keeps its screen size when zooming", () =>
{
    var label = new AnnotationMeasure(new(-100, 0, 0), new(100, 0, 0), 12.5);
    var camera = new AnnotationCamera(new(0, 0, 1000), new(1, 0, 0), new(0, 1, 0), 2000, 2000, 0, 0, 1);
    var a = AnnotationGeometry.Build(new[] { label }, camera);
    var b = AnnotationGeometry.Build(new[] { label }, camera with { MmPerPixel = 2, WidthMm = 4000, HeightMm = 4000 });
    Assert(a.Count == b.Count && a.Count > 1);
    for (var i = 1; i < a.Count; i++)
        Assert(Math.Abs(RouteGeometry.Distance(a[i].A, a[i].B) * 2 - RouteGeometry.Distance(b[i].A, b[i].B)) < 1e-7);
});
Check("3D label projection honors camera offsets and rejects invalid frames", () =>
{
    var label = new AnnotationMeasure(new(9900, 0, 0), new(10100, 0, 0), 12.5);
    var camera = new AnnotationCamera(new(0, 0, 1000), new(1, 0, 0), new(0, 1, 0), 2000, 2000, 0, 0, 1);
    Assert(AnnotationGeometry.Build(new[] { label }, camera).Count == 0);
    Assert(AnnotationGeometry.Build(new[] { label }, camera with { OffsetXmm = 10000 }).Count > 0);
    Assert(AnnotationGeometry.Build(new[] { label }, camera with { MmPerPixel = 0 }).Count == 0);
    Assert(AnnotationGeometry.Build(new[] { label }, camera with { MmPerPixel = double.NaN }).Count == 0);
});
Check("3D annotation geometry is finite and bounded for crowded views and end-on legs", () =>
{
    var label = new AnnotationMeasure(new(0, 0, -50), new(0, 0, 50), 112);
    var camera = new AnnotationCamera(new(0, 0, 1000), new(1, 0, 0), new(0, 1, 0), 2000, 2000, 0, 0, 1);
    var lines = AnnotationGeometry.Build(Enumerable.Repeat(label, 1000).ToArray(), camera);
    Assert(lines.Count > 0 && lines.Count <= AnnotationGeometry.MaximumLines);
    Assert(lines.Count == AnnotationGeometry.Build(new[] { label }, camera).Count * AnnotationGeometry.MaximumVisible);
    Assert(lines.All(l => double.IsFinite(l.A.X + l.A.Y + l.A.Z + l.B.X + l.B.Y + l.B.Z)));
    Assert(AnnotationGeometry.Build(new[] { label with { EnvelopeRadiusMm = double.NaN } }, camera).Count == 0);
});
Check("Create failure stays visible through cursor validation and navigation refreshes", () =>
{
    var feedback = new RouteCommitFeedback();
    Assert(feedback.Status("Ready", "") == "Ready");
    Assert(feedback.Status("Ready", "Cursor too short") == "Cursor too short");
    feedback.Reject(new InvalidOperationException("Pipe tap creation failed"), "PIPE TAP · main 123");
    Assert(feedback.Error is not null && feedback.Error.Contains("Pipe tap creation failed"));
    for (var i = 0; i < 100; i++)
    {
        Assert(feedback.Status("Plane changed", "Segment too short") == feedback.Error);
        Assert(feedback.Status("Hold Space to navigate", "") == feedback.Error);
    }
    Assert(feedback.Details!.Contains("PIPE TAP · main 123"));
});
Check("Create feedback preserves nested errors and only clears on explicit reset", () =>
{
    var feedback = new RouteCommitFeedback();
    feedback.Reject(new InvalidOperationException("Could not create tee", new ArgumentException("No compatible fitting size")), "MID-PIPE TEE");
    Assert(feedback.Details!.Contains("Could not create tee") && feedback.Details.Contains("No compatible fitting size"));
    feedback.Clear();
    Assert(feedback.Error is null && feedback.Details is null);
    Assert(feedback.Status("Point accepted", "") == "Point accepted");
    Assert(feedback.Status("Point accepted", "Cursor invalid") == "Cursor invalid");
    feedback.Reject(new InvalidOperationException("Second attempt failed"), "Retry");
    Assert(feedback.Error!.Contains("Second attempt failed") && !feedback.Details!.Contains("Could not create tee"));
});
Check("a single accepted perpendicular cyan leg is eligible for tee or tap Create", () =>
{
    var draft = new ViewportRouteDraft(new(0, 0, 0), null, 3, branchAxis: new RoutePoint(1, 0, 0));
    Assert(!draft.CanCommit);
    draft.Accept(new(0, 1000, 0));
    Assert(draft.CanCommit && draft.ClickedCount == 2);
    var feedback = new RouteCommitFeedback();
    feedback.Reject(new InvalidOperationException("Host fitting failure"), "TEE/TAP");
    // Failure feedback is not allowed to erase/reposition accepted route points.
    Assert(draft.CanCommit && draft.Anchor == new RoutePoint(0, 1000, 0));
    draft.Undo(); feedback.Clear();
    Assert(!draft.CanCommit && draft.ClickedCount == 1 && feedback.Error is null);
});
Check("pipe spud main attachment does not require its opening to equal the main diameter", () =>
{
    var opening = new PipeTapPortSnapshot(true, true, 25);
    var mainBody = new PipeTapPortSnapshot(true, false, 50);
    PipeTapGeometry.ValidatePortPair(opening, mainBody, physicallyConnected: true, mainAttachment: true);
    PipeTapGeometry.ValidatePortPair(opening, mainBody with { RadiusMm = 25 }, true, true);
    // This is a host-body attachment, never a license for a mismatched branch joint.
    Reject(() => PipeTapGeometry.ValidatePortPair(opening, mainBody with { IsEnd = true }, true, true));
    Reject(() => PipeTapGeometry.ValidatePortPair(opening, mainBody, false, true));
});
Check("pipe tap branch verification still rejects reductions and non-endpoint joints", () =>
{
    var opening = new PipeTapPortSnapshot(true, true, 25);
    var branchEnd = new PipeTapPortSnapshot(true, true, 25);
    PipeTapGeometry.ValidatePortPair(opening, branchEnd, true, false);
    Reject(() => PipeTapGeometry.ValidatePortPair(opening, branchEnd with { RadiusMm = 50 }, true, false));
    Reject(() => PipeTapGeometry.ValidatePortPair(opening, branchEnd with { RadiusMm = 25.001 }, true, false));
    Reject(() => PipeTapGeometry.ValidatePortPair(opening, branchEnd with { IsEnd = false }, true, false));
    Reject(() => PipeTapGeometry.ValidatePortPair(opening, branchEnd, false, false));
});
Check("both pipe tap port roles require round piping and valid numeric dimensions", () =>
{
    var port = new PipeTapPortSnapshot(true, true, 25);
    foreach (var mainAttachment in new[] { false, true })
    {
        var owner = port with { IsEnd = !mainAttachment };
        Reject(() => PipeTapGeometry.ValidatePortPair(port with { RoundPiping = false }, owner, true, mainAttachment));
        Reject(() => PipeTapGeometry.ValidatePortPair(port, owner with { RoundPiping = false }, true, mainAttachment));
        foreach (var radius in new[] { 0d, -1d, double.NaN, double.PositiveInfinity })
        {
            Reject(() => PipeTapGeometry.ValidatePortPair(port with { RadiusMm = radius }, owner, true, mainAttachment));
            Reject(() => PipeTapGeometry.ValidatePortPair(port, owner with { RadiusMm = radius }, true, mainAttachment));
        }
    }
});
Check("system family counts deduplicate network/terminal/base-equipment overlap", () =>
{
    var valve = new SystemFamilyMember(100, 10, "Pipe Accessories", "Valve", "DN50");
    var groups = SystemFamilyInventory.Group(new[] { valve, valve, valve with { ElementId = 101 },
        new SystemFamilyMember(200, 20, "Pipes", "Pipes", "Steel") });
    Assert(groups.Count == 2 && groups.Sum(g => g.Count) == 3);
    Assert(groups.Single(g => g.TypeId == 10).ElementIds.SequenceEqual(new long[] { 100, 101 }));
});
Check("same family/type names with different actual type IDs remain independently selectable", () =>
{
    var member = new SystemFamilyMember(1, 10, "Pipe Accessories", "Valve", "DN50");
    var groups = SystemFamilyInventory.Group(new[] { member, member with { ElementId = 2, TypeId = 11 } });
    Assert(groups.Count == 2);
    Assert(SystemFamilyInventory.SelectedGroupIds(groups, UnknownSizeKeys(11)).SequenceEqual(new long[] { 2 }));
    Assert(SystemFamilyInventory.SelectedGroupIds(groups, UnknownSizeKeys(10, 10, 11, 999)).SequenceEqual(new long[] { 1, 2 }));
});
Check("family search is case-insensitive multi-term and never broadens the system snapshot", () =>
{
    var groups = SystemFamilyInventory.Group(new[] {
        new SystemFamilyMember(100, 10, "Pipe Accessories", "Isolation Valve", "DN50"),
        new SystemFamilyMember(101, 11, "Pipe Accessories", "Isolation Valve", "DN25"),
        new SystemFamilyMember(102, 12, "Pipe Fittings", "Elbow", "DN50") });
    Assert(groups.All(g => SystemFamilyInventory.Matches(g, "  ")));
    Assert(groups.Count(g => SystemFamilyInventory.Matches(g, "VALVE dn50")) == 1);
    Assert(!groups.Any(g => SystemFamilyInventory.Matches(g, "Valve DN100")));
    Assert(groups.Count(g => SystemFamilyInventory.Matches(g, "pipe\tvalve")) == 2);
    var checkedTypes = groups.Where(g => SystemFamilyInventory.Matches(g, "valve")).Select(g => g.TypeId).ToArray();
    // Changing the search doesn't erase checks or select identically named owners elsewhere.
    Assert(SystemFamilyInventory.SelectedGroupIds(groups, checkedTypes.Select(id => new SystemFamilyKey(id, SystemFamilySize.Unknown))).SequenceEqual(new long[] { 100, 101 }));
    Assert(!SystemFamilyInventory.SelectedGroupIds(groups, checkedTypes.Select(id => new SystemFamilyKey(id, SystemFamilySize.Unknown))).Contains(999));
});
Check("separate actual-system snapshots do not mix shared family types", () =>
{
    var systemA = SystemFamilyInventory.Group(new[] { new SystemFamilyMember(10, 5, "Pipe Fittings", "Elbow", "50") });
    var systemB = SystemFamilyInventory.Group(new[] { new SystemFamilyMember(20, 5, "Pipe Fittings", "Elbow", "50") });
    Assert(SystemFamilyInventory.SelectedGroupIds(systemA, UnknownSizeKeys(5)).SequenceEqual(new long[] { 10 }));
    Assert(SystemFamilyInventory.SelectedGroupIds(systemB, UnknownSizeKeys(5)).SequenceEqual(new long[] { 20 }));
    Assert(SystemFamilyInventory.Group(Array.Empty<SystemFamilyMember>()).Count == 0);
    Assert(SystemFamilyInventory.SelectedGroupIds(systemA, Array.Empty<SystemFamilyKey>()).Count == 0);
});
Check("System Type scope includes separate networks and disconnected native assignments", () =>
{
    var candidates = new[] {
        (Member: new SystemFamilyMember(1, 10, "Pipe Accessories", "Valve", "DN50"), Types: new long[] { 100 }),
        (Member: new SystemFamilyMember(2, 10, "Pipe Accessories", "Valve", "DN50"), Types: new long[] { 100 }),
        // Native type assignment suffices; no connected-system instance ID is required.
        (Member: new SystemFamilyMember(3, 10, "Pipe Accessories", "Valve", "DN50"), Types: new long[] { 100 }),
        (Member: new SystemFamilyMember(4, 10, "Pipe Accessories", "Valve", "DN50"), Types: new long[] { 101 }),
        (Member: new SystemFamilyMember(5, 10, "Pipe Accessories", "Valve", "DN50"), Types: Array.Empty<long>()) };
    var groups = SystemFamilyInventory.Group(candidates.Where(c => SystemFamilyInventory.HasSystemType(100, c.Types)).Select(c => c.Member));
    Assert(groups.Count == 1 && groups[0].Count == 3);
    Assert(SystemFamilyInventory.SelectedGroupIds(groups, UnknownSizeKeys(10)).SequenceEqual(new long[] { 1, 2, 3 }));
});
Check("System Type filter uses exact type identity and deduplicates multi-system equipment", () =>
{
    Assert(SystemFamilyInventory.HasSystemType(100, new long[] { 99, 100, 100 }));
    Assert(!SystemFamilyInventory.HasSystemType(100, new long[] { 101 }));
    Assert(!SystemFamilyInventory.HasSystemType(100, Array.Empty<long>()));
    var equipment = new SystemFamilyMember(1, 20, "Mechanical Equipment", "Pump", "A");
    var groups = SystemFamilyInventory.Group(new[] { equipment, equipment });
    Assert(groups[0].Count == 1);
});
Check("explicit Family filter combines with type-scoped inventory without substring leakage", () =>
{
    var groups = SystemFamilyInventory.Group(new[] {
        new SystemFamilyMember(1, 10, "Pipe Accessories", "Valve", "DN50"),
        new SystemFamilyMember(2, 11, "Pipe Accessories", "Valve", "DN25"),
        new SystemFamilyMember(3, 12, "Pipe Accessories", "Valve actuator", "A"),
        new SystemFamilyMember(4, 13, "Duct Accessories", "Valve", "50") });
    var family = groups.Where(g => SystemFamilyInventory.MatchesFamily(g, "Pipe Accessories", "Valve")).ToArray();
    Assert(family.Length == 2 && family.Sum(g => g.Count) == 2);
    Assert(family.Count(g => SystemFamilyInventory.Matches(g, "DN50")) == 1);
    Assert(groups.All(g => SystemFamilyInventory.MatchesFamily(g, null, null)));
    Assert(!groups.Any(g => SystemFamilyInventory.MatchesFamily(g, "Pipe Accessories", "Missing")));
});
Check("size filter splits one element type by instance size and selects only the checked size", () =>
{
    var fifty = SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Round, 50) });
    var twentyFive = SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Round, 25) });
    var member = new SystemFamilyMember(1, 10, "Pipe Accessories", "Valve", "Variable", fifty);
    var groups = SystemFamilyInventory.Group(new[] { member, member with { ElementId = 2, Size = twentyFive }, member with { ElementId = 3 } });
    Assert(groups.Count == 2 && groups.Sum(g => g.Count) == 3);
    var checkedKeys = new[] { new SystemFamilyKey(10, fifty) };
    Assert(SystemFamilyInventory.SelectedGroupIds(groups, checkedKeys.Concat(checkedKeys)).SequenceEqual(new long[] { 1, 3 }));
    Assert(groups.Count(g => SystemFamilyInventory.Matches(g, "Valve 50")) == 1);
    // Same IDs after a size change must not pass the pre-action same-scope revalidation.
    var changed = SystemFamilyInventory.Group(new[] { member with { Size = twentyFive } });
    Assert(SystemFamilyInventory.SelectedGroupIds(changed, checkedKeys).Count == 0);
    Assert(SystemFamilyInventory.SelectedGroupIds(groups, Array.Empty<SystemFamilyKey>()).Count == 0);
});
Check("size signatures are invariant and distinguish single-size, reducer, rectangular and oval", () =>
{
    var previous = CultureInfo.CurrentCulture;
    try
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        var round = new SystemPortSize(SystemSizeShape.Round, 50.8);
        Assert(SystemFamilySize.Format(new[] { round, round }) == "Ø 50.8 mm");
        var reducer = SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Round, 50), new SystemPortSize(SystemSizeShape.Round, 25) });
        Assert(reducer == "Ø 25 mm / Ø 50 mm" && reducer != "Ø 50 mm");
        Assert(SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Rectangular, 400, 200) }) == "RECT 400 × 200 mm");
        Assert(SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Oval, 400, 200) }) == "OVAL 400 × 200 mm");
        Assert(SystemFamilySize.Format(new[] { round with { A = 50.80000001 } }) == "Ø 50.8 mm");
    }
    finally { CultureInfo.CurrentCulture = previous; }
});
Check("missing or invalid size remains explicitly Not available rather than guessed", () =>
{
    Assert(SystemFamilySize.Format(Array.Empty<SystemPortSize>()) == SystemFamilySize.Unknown);
    foreach (var value in new[] { 0d, -1d, double.NaN, double.PositiveInfinity })
    {
        Assert(SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Round, value) }) == SystemFamilySize.Unknown);
        Assert(SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Rectangular, 50, value) }) == SystemFamilySize.Unknown);
    }
    Assert(SystemFamilySize.Format(new[] { new SystemPortSize((SystemSizeShape)99, 25) }) == SystemFamilySize.Unknown);
    Assert(SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Round, 0.00001) }) == SystemFamilySize.Unknown);
    Assert(SystemFamilySize.Format(new[] { new SystemPortSize(SystemSizeShape.Round, 50), new SystemPortSize(SystemSizeShape.Round, double.NaN) }) == SystemFamilySize.Unknown);
});
Check("Tab Q toggles 45-degree locking without changing any current viewport plane", () =>
{
    foreach (var plane in ViewportPlanes.All)
    {
        var draft = new ViewportRouteDraft(new(100, 200, 300), null, 3);
        draft.SelectPlane(plane);
        draft.CyclePlane(false, 1000);
        Assert(draft.TryLetter('Q', 1050) && draft.Plane == plane && draft.Diagonal45);
        var frame = ViewportPlanes.Frame(plane);
        var candidate = ViewportGeometry.Add(draft.Anchor, ViewportGeometry.Add(ViewportGeometry.Scale(frame.U, 1000), ViewportGeometry.Scale(frame.V, -500)));
        var delta = ViewportGeometry.Subtract(draft.Constrain(candidate), draft.Anchor);
        Assert(Math.Abs(ViewportGeometry.Dot(delta, frame.Normal)) < 1e-8);
        Assert(Math.Abs(ViewportGeometry.Dot(delta, frame.U) - 750) < 1e-8);
        Assert(Math.Abs(ViewportGeometry.Dot(delta, frame.V) + 750) < 1e-8);
        draft.CyclePlane(true, 1100);
        Assert(draft.TryLetter('q', 1150) && draft.Plane == plane && !draft.Diagonal45);
        Assert(draft.Ortho);
    }
});
Check("Tab Q prefix is one-shot, expires, and cancels for other actions", () =>
{
    var draft = new ViewportRouteDraft(new(0, 0, 0), null, 3);
    Assert(!draft.TryLetter('Q', 100));
    draft.CyclePlane(false, 1000);
    Assert(!draft.TryLetter('Q', 2201) && draft.Plane == ViewportPlane.XZ && !draft.Diagonal45);
    draft.CyclePlane(false, 3000); draft.Compass.CancelPrefix();
    Assert(!draft.TryLetter('Q', 3100) && !draft.Diagonal45);
    draft.CyclePlane(false, 4000);
    Assert(draft.TryLetter('Q', 4100));
    Assert(!draft.TryLetter('Q', 4150) && draft.Diagonal45);
    draft.CyclePlane(false, 5000); Assert(draft.TryLetter('N', 5050) && !draft.Diagonal45);
    draft.Toggle45(); draft.CyclePlane(false, 6000);
    Assert(draft.TryLetter('F', 6050) && !draft.Diagonal45 && draft.Compass.Direction is null);
});
Check("45-degree button clears compass without changing plane and preserves free mode on toggle off", () =>
{
    var draft = new ViewportRouteDraft(new(0, 0, 0), null, 3) { Ortho = false };
    draft.CyclePlane(false, 1000); Assert(draft.TryLetter('N', 1050));
    var plane = draft.Plane;
    draft.Toggle45(); Assert(draft.Plane == plane && draft.Compass.Direction is null && draft.Diagonal45);
    draft.Toggle45(); Assert(draft.Plane == plane && !draft.Diagonal45 && !draft.Ortho);
    draft.CyclePlane(false, 2000); Assert(draft.TryLetter('E', 2050));
    plane = draft.Plane;
    draft.CyclePlane(false, 3000); Assert(draft.TryLetter('Q', 3050));
    Assert(draft.Plane == plane && draft.Compass.Direction is null && draft.Diagonal45);
});
Check("45-degree in-plane locking keeps all four quadrants and arbitrary anchor positions", () =>
{
    var anchor = new RoutePoint(250, -100, 800);
    foreach (var u in new[] { -1000d, 1000d })
    foreach (var v in new[] { -500d, 500d })
    {
        var p = ViewportPlanes.Constrain(new(anchor.X + u, anchor.Y + v, 9000), anchor, ViewportPlane.XY, 250, true, true);
        Assert(p.Z == anchor.Z && Math.Abs(p.X - anchor.X) == 750 && Math.Abs(p.Y - anchor.Y) == 750);
        Assert(Math.Sign(p.X - anchor.X) == Math.Sign(u) && Math.Sign(p.Y - anchor.Y) == Math.Sign(v));
    }
});
Check("family connector finish requires a usable straight outward approach", () =>
{
    var point = new RoutePoint(100, 200, 300);
    FamilyConnectorGeometry.ValidateApproach(point, new(1, 0, 0), new(1100, 200, 300), 3);
    FamilyConnectorGeometry.ValidateApproach(point, new(0, 0, -1), new(100, 200, -700), 3);
    FamilyConnectorGeometry.ValidateApproach(point, new(1, 1, 0), new(1100, 1200, 300), 3);
    Reject(() => FamilyConnectorGeometry.ValidateApproach(point, new(1, 0, 0), new(-900, 200, 300), 3));
    Reject(() => FamilyConnectorGeometry.ValidateApproach(point, new(1, 0, 0), new(1100, 1200, 300), 3));
    Reject(() => FamilyConnectorGeometry.ValidateApproach(point, new(1, 0, 0), point, 3));
    Reject(() => FamilyConnectorGeometry.ValidateApproach(point, new(0, 0, 0), new(1100, 200, 300), 3));
    Reject(() => FamilyConnectorGeometry.ValidateApproach(point, new(1, 0, 0), new(double.NaN, 200, 300), 3));
    Reject(() => FamilyConnectorGeometry.ValidateApproach(point, new(1, 0, 0), new(1100, 200, 300), -1));
    Reject(() => FamilyConnectorGeometry.ValidateApproach(point, new(double.MaxValue, 0, 0), new(1100, 200, 300), 3));
});
Check("family connector sizing is exact and rectangular W/H may be exchanged", () =>
{
    Assert(FamilyConnectorGeometry.SameRound(100, 100.0005));
    Assert(!FamilyConnectorGeometry.SameRound(100, 100.002));
    Assert(!FamilyConnectorGeometry.SameRound(0, 0));
    Assert(!FamilyConnectorGeometry.SameRound(double.NaN, 100));
    Assert(FamilyConnectorGeometry.SameRectangle(400, 200, 400, 200));
    Assert(FamilyConnectorGeometry.SameRectangle(400, 200, 200, 400));
    Assert(!FamilyConnectorGeometry.SameRectangle(400, 200, 400, 201));
    Assert(!FamilyConnectorGeometry.SameRectangle(400, 200, 400, 0));
});
Check("starting from a family connector departs straight along its outward axis", () =>
{
    var point = new RoutePoint(100, 200, 300);
    FamilyConnectorGeometry.ValidateDeparture(point, new(1, 0, 0), new(1100, 200, 300), 3);
    FamilyConnectorGeometry.ValidateDeparture(point, new(0, 0, 1), new(100, 200, 900), 3);
    FamilyConnectorGeometry.ValidateDeparture(point, new(-1, 0, 0), new(-900, 200, 300), 3);
    Reject(() => FamilyConnectorGeometry.ValidateDeparture(point, new(1, 0, 0), new(-900, 200, 300), 3));
    Reject(() => FamilyConnectorGeometry.ValidateDeparture(point, new(1, 0, 0), new(1100, 1200, 300), 3));
    Reject(() => FamilyConnectorGeometry.ValidateDeparture(point, new(1, 0, 0), new(101, 200, 300), 3));
    Reject(() => FamilyConnectorGeometry.ValidateDeparture(point, new(1, 0, 0), point, 3));
    Reject(() => FamilyConnectorGeometry.ValidateDeparture(point, new(0, 0, 0), new(1100, 200, 300), 3));
    Reject(() => FamilyConnectorGeometry.ValidateDeparture(point, new(double.NaN, 0, 0), new(1100, 200, 300), 3));
    Reject(() => FamilyConnectorGeometry.ValidateDeparture(point, new(1, 0, 0), new(1100, 200, 300), 0));
});
Check("family connector ledger permits only the explicit new port link and no geometry/metadata changes", () =>
{
    var previous = new BomTrimLink(10, "other family port->old pipe");
    var added = new BomTrimLink(20, "selected family port->new route end");
    // A real equipment port: identity, shape, size, position, its own plane, and a flow axis.
    var port = new BomTrimPort("DomainPiping:End:Round:0.8:(10,20,30):(1,0,0):(0,1,0)", "(0,0,-1)");
    var other = new BomTrimPort("DomainPiping:End:Round:0.8:(10,20,40):(1,0,0):(0,1,0)", "(0,0,-1)");
    var before = new BomTrimState("FamilyInstance", 1, "geometry+placement", "material takeoff", "writable parameters",
        new[] { previous }, new[] { port, other });
    var expected = before with { Connections = new[] { previous, added } };
    var empty = new Dictionary<BomTrimLink, BomTrimLink>();
    Assert(BomTrimStateCheck.Unchanged(expected, expected, empty, out _));
    Assert(!BomTrimStateCheck.Unchanged(expected, before, empty, out _));
    Assert(!BomTrimStateCheck.Unchanged(expected, expected with { Connections = new[] { added } }, empty, out _));
    Assert(!BomTrimStateCheck.Unchanged(expected, expected with { Connections = new[] { previous, added with { Ports = "wrong family port" } } }, empty, out _));
    Assert(!BomTrimStateCheck.Unchanged(expected, expected with { Geometry = "family moved" }, empty, out _));
    Assert(!BomTrimStateCheck.Unchanged(expected, expected with { Materials = "material changed" }, empty, out _));
    Assert(!BomTrimStateCheck.Unchanged(expected, expected with { Parameters = "metadata changed" }, empty, out _));
    // Attaching the run flips the port's flow axis: nothing moved, so this must be accepted, and
    // the reason must not accuse the geometry.
    var flipped = new BomTrimPort(port.Profile, "(0,0,1)");
    var flippedState = expected with { Ports = new[] { other, flipped } };   // order must not matter
    Assert(BomTrimStateCheck.Unchanged(expected, flippedState, empty, out var flipReason));
    Assert(flipReason.Contains("ports"));
    // A moved, resized or retyped opening is still refused, and the message names both sides.
    Assert(!BomTrimStateCheck.Unchanged(expected, expected with { Ports = new[] { other, port with { Profile = port.Profile.Replace(":0.8:", ":0.5:") } } }, empty, out var portReason));
    Assert(portReason.Contains("connector port changed"));
    // A geometry difference must name the tokens, not just the category.
    var detailed = expected with { Detail = new[] { "solid:1:2", "curve:a" } };
    Assert(!BomTrimStateCheck.Unchanged(detailed, detailed with { Geometry = "other geometry", Detail = new[] { "solid:1:2", "curve:b" } }, empty, out var geometryReason));
    Assert(geometryReason.Contains("Gone: curve:a") && geometryReason.Contains("New: curve:b"));
    // Without retained detail the message stays generic instead of inventing a cause.
    Assert(!BomTrimStateCheck.Unchanged(expected, expected with { Geometry = "other geometry" }, empty, out var blindReason));
    Assert(!blindReason.Contains("Gone:"));
});
Check("pipe tap seating keeps the new branch collinear and its far endpoint usable", () =>
{
    var anchor = new RoutePoint(100, 200, 300);
    var far = new RoutePoint(100, 3200, 300);
    PipeTapGeometry.ValidateBranchSeat(anchor, far, new(100, 275, 300), new(0, 1, 0), 3);
    PipeTapGeometry.ValidateBranchSeat(anchor, far, anchor, new(0, 1, 0), 3); // coincident free ends need only ConnectTo
    PipeTapGeometry.ValidateBranchSeat(anchor, new(100, -2800, 300), new(100, 125, 300), new(0, -1, 0), 3);
    PipeTapGeometry.ValidateBranchSeat(anchor, new(100, 200, 3300), new(100, 200, 375), new(0, 0, 1), 3);
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, far, new(100, 275, 301), new(0, 1, 0), 3)); // no lateral offset/dogleg
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, far, new(100, 125, 300), new(0, 1, 0), 3)); // wrong side of main
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, far, new(100, 275, 300), new(0, -1, 0), 3)); // wrong-facing fitting
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, far, new(100, 3198, 300), new(0, 1, 0), 3)); // short remnant
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, far, new(100, 3300, 300), new(0, 1, 0), 3)); // beyond far end
});
Check("pipe tap seating rejects missing or nonfinite direction/length evidence", () =>
{
    var anchor = new RoutePoint(0, 0, 0); var far = new RoutePoint(0, 1000, 0); var port = new RoutePoint(0, 75, 0);
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, far, port, new(0, 0, 0), 3));
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, anchor, port, new(0, 1, 0), 3));
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, far, port with { Y = double.NaN }, new(0, 1, 0), 3));
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, far, port, new(0, 1, 0), double.NaN));
    Reject(() => PipeTapGeometry.ValidateBranchSeat(anchor, far, port, new(0, 1, 0), -1));
});
Check("custom rectangular fitting local W/H swap is accepted only with exchanged physical axes", () =>
{
    var x = new RoutePoint(1, 0, 0); var y = new RoutePoint(0, 1, 0); var z = new RoutePoint(0, 0, 1);
    Assert(DuctGeometry.SameRectangularOpening(600, 500, x, y, 600, 500, x, y, 0.001));
    Assert(DuctGeometry.SameRectangularOpening(600, 500, x, y, 500, 600, y, x, 0.001));
    Assert(DuctGeometry.SameRectangularOpening(600, 500, x, y, 500, 600, new(0, -1, 0), x, 0.001));
    Assert(!DuctGeometry.SameRectangularOpening(600, 500, x, y, 500, 600, x, y, 0.001)); // actually rotated opening
    Assert(!DuctGeometry.SameRectangularOpening(600, 500, x, y, 600, 500, y, x, 0.001));
    Assert(!DuctGeometry.SameRectangularOpening(600, 500, x, y, 600, 400, x, y, 0.001)); // reducer
    Assert(!DuctGeometry.SameRectangularOpening(600, 500, x, y, 500, 600, y, z, 0.001)); // different opening plane
});
Check("custom rectangular fitting comparison is independent of global duct roll and connector axis signs", () =>
{
    var x = new RoutePoint(0.6, 0, 0.8); var y = new RoutePoint(0, -1, 0);
    Assert(DuctGeometry.SameRectangularOpening(600, 500, x, y, 500, 600, y, x, 0.001));
    Assert(DuctGeometry.SameRectangularOpening(500, 600, y, x, 600, 500, x, y, 0.001));
    Assert(DuctGeometry.SameRectangularOpening(600, 500, x, y, 600, 500, new(-0.6, 0, -0.8), new(0, 1, 0), 0.001));
    var diagonal = new RoutePoint(Math.Sqrt(0.5), Math.Sqrt(0.5), 0);
    var perpendicular = new RoutePoint(-Math.Sqrt(0.5), Math.Sqrt(0.5), 0);
    Assert(!DuctGeometry.SameRectangularOpening(600, 600, new(1, 0, 0), new(0, 1, 0), 600, 600, diagonal, perpendicular, 0.001));
    Assert(DuctGeometry.SameRectangularOpening(600, 600, new(1, 0, 0), new(0, 1, 0), 600, 600, new(0, 1, 0), new(-1, 0, 0), 0.001));
});
Check("custom rectangular fitting comparison rejects invalid dimensions and frame evidence", () =>
{
    var x = new RoutePoint(1, 0, 0); var y = new RoutePoint(0, 1, 0);
    Assert(!DuctGeometry.SameRectangularOpening(600, 500, x, x, 600, 500, x, y, 0.001));
    Assert(!DuctGeometry.SameRectangularOpening(600, 500, x, y, 600, 500, new(0, 0, 0), y, 0.001));
    foreach (var invalid in new[] { 0d, -1d, double.NaN, double.PositiveInfinity })
        Assert(!DuctGeometry.SameRectangularOpening(invalid, 500, x, y, 600, 500, x, y, 0.001));
    Assert(!DuctGeometry.SameRectangularOpening(600, 500, x, y, 600, 500, x, y, -1));
    Assert(!DuctGeometry.SameRectangularOpening(600, 500, x, y, 600, 500, x, y, double.NaN));
    Assert(!DuctGeometry.SameRectangularOpening(600, 500, x with { X = double.NaN }, y, 600, 500, x, y, 0.001));
});
Check("finite 2D cut stroke intersects horizontal, vertical and diagonal projected centerlines", () =>
{
    // The previous elevation-plane cutter could not cut a horizontal pipe at all.
    var verticalStroke = new BomCutStroke(5, -10, 5, 10);
    Assert(verticalStroke.Crosses(0, 0, 10, 0, out var t) && t == 0.5);
    Assert(verticalStroke.Crosses(10, 0, 0, 0, out t) && t == 0.5); // reversed run
    Assert(!verticalStroke.Crosses(0, 1, 4, 1, out _)); // stroke does not reach run
    Assert(!verticalStroke.Crosses(6, -2, 6, 2, out _)); // projected parallel line
    Assert(!verticalStroke.Crosses(5, -3, 5, 3, out _)); // coincident/overlapping: no unique crossing
    var diagonal = new BomCutStroke(0, 0, 10, 10);
    Assert(diagonal.Crosses(0, 10, 10, 0, out t) && Math.Abs(t - 0.5) < 1e-12);
    Assert(!diagonal.Crosses(-5, 15, -1, 11, out _)); // bounding boxes cannot substitute for a finite intersection
});
Check("finite 2D cut stroke supports reversed drawing, endpoint hits and validation", () =>
{
    foreach (var stroke in new[] { new BomCutStroke(-30, -10, -30, 10), new BomCutStroke(-30, 10, -30, -10) })
    {
        Assert(stroke.Crosses(-50, 0, -10, 0, out var t) && t == 0.5);
        Assert(stroke.Crosses(-50, 0, -30, 0, out t) && t == 1); // endpoint of the projected run meets the stroke
    }
    Reject(() => new BomCutStroke(0, 0, 0, 0).Validate());
    Reject(() => new BomCutStroke(double.NaN, 0, 1, 1).Validate());
    Reject(() => new BomCutStroke(0, 0, double.PositiveInfinity, 1).Validate());
    Reject(() => new BomCutStroke(0, 0, 1, 1).Crosses(0, double.NaN, 0, 1, out _));
});
Check("finite screen mapping follows both axes and accounts for screen-down Y", () =>
{
    var mapping = new BomTrimScreenMapping(100, 200, 0.5, 0.25);
    var point = mapping.ViewPointAt(120, 160, 10, 20);
    Assert(point.X == 20 && point.Y == 30);
    point = mapping.ViewPointAt(80, 240, 10, 20);
    Assert(point.X == 0 && point.Y == 10);
    Reject(() => new BomTrimScreenMapping(0, 0, 0, 1).ViewPointAt(1, 1, 0, 0));
});
Check("finite samurai stroke rejects off-crop hits including nonrectangular crop corners", () =>
{
    var rectangle = new[] { new RoutePoint(0, 0, 0), new RoutePoint(100, 0, 0), new RoutePoint(100, 100, 0), new RoutePoint(0, 100, 0) };
    Assert(BomCutCrop.Contains(rectangle, new(50, 50, 0)));
    Assert(BomCutCrop.Contains(rectangle, new(0, 50, 0)));
    Assert(!BomCutCrop.Contains(rectangle, new(101, 50, 0)));
    var triangle = new[] { new RoutePoint(0, 0, 0), new RoutePoint(100, 0, 0), new RoutePoint(0, 100, 0) };
    Assert(BomCutCrop.Contains(triangle, new(20, 20, 0)));
    Assert(!BomCutCrop.Contains(triangle, new(80, 80, 0)));
    Assert(BomCutCrop.Contains(triangle.Reverse().ToArray(), new(20, 20, 0)));
    Reject(() => BomCutCrop.Contains(Array.Empty<RoutePoint>(), new(0, 0, 0)));
});
Check("finite samurai stroke respects near/far depth rather than an infinite cutting plane", () =>
{
    Assert(BomCutCrop.InDepth(-5, -10, 0, true));
    Assert(!BomCutCrop.InDepth(-11, -10, 0, true));
    Assert(!BomCutCrop.InDepth(1, -10, 0, true));
    Assert(BomCutCrop.InDepth(-100, -10, 0, false)); // no far clipping
    Assert(!BomCutCrop.InDepth(1, -10, 0, false)); // near bound still applies
    Reject(() => BomCutCrop.InDepth(0, 1, -1, true));
    Reject(() => BomCutCrop.InDepth(double.NaN, -10, 0, true));
});
Check("BOM gap keeps two pieces with one millimetre centered on a projected stroke crossing", () =>
{
    var plan = BomGapGeometry.PlanAtFraction(0.5, BomGapCut.GapFeet, 100, 3);
    Assert(plan.Decision == BomGapDecision.Split);
    Assert(Math.Abs(plan.FirstFraction - (0.5 - BomGapCut.GapFeet / 200)) < 1e-12);
    Assert(Math.Abs(plan.SecondFraction - (0.5 + BomGapCut.GapFeet / 200)) < 1e-12);
    Assert(Math.Abs((plan.SecondFraction - plan.FirstFraction) * 100 - BomGapCut.GapFeet) < 1e-12);
});
Check("BOM gap is measured along sloped centerlines and supports reversed endpoint orientation", () =>
{
    var forward = BomGapGeometry.Plan(new(25, 1), 0, 100, 200, 3);
    var reverse = BomGapGeometry.Plan(new(25, 1), 100, 0, 200, 3);
    Assert(forward.Decision == BomGapDecision.Split && reverse.Decision == BomGapDecision.Split);
    Assert(Math.Abs(forward.FirstFraction * 200 - 49.5) < 1e-12);
    Assert(Math.Abs((1 - reverse.SecondFraction) * 200 - 49.5) < 1e-12);
    Assert(Math.Abs((forward.SecondFraction - forward.FirstFraction) * 100 - 0.5) < 1e-12); // vertical opening is 0.5 mm, along-run opening is 1 mm
});
Check("BOM gap leaves all noncrossing straights on both sides unchanged", () =>
{
    foreach (var (start, end) in new[] { (0d, 10d), (60d, 100d), (70d, 60d), (5d, 5d) })
        Assert(BomGapGeometry.Plan(new(50, 1), start, end, 100, 3).Decision == BomGapDecision.Unchanged);
    Assert(BomGapGeometry.Plan(new(50, 1), 50, 50, 100, 3).Decision == BomGapDecision.Review);
});
Check("BOM centered gap skips endpoints and short retained pieces instead of deleting a side", () =>
{
    foreach (var elevation in new[] { 0d, 100d, 0.25, 99.75, 3d, 97d })
        Assert(BomGapGeometry.Plan(new(elevation, 1), 0, 100, 100, 3).Decision == BomGapDecision.Review);
    Assert(BomGapGeometry.Plan(new(50, 101), 0, 100, 100, 3).Decision == BomGapDecision.Review);
});
Check("BOM gap validates units, negative elevations and total retained length", () =>
{
    foreach (var elevation in new[] { -75d, -50d, -25d })
    {
        var plan = BomGapGeometry.Plan(new(elevation, 1), -100, 0, 200, 3);
        Assert(plan.Decision == BomGapDecision.Split);
        Assert(Math.Abs(plan.FirstFraction * 200 + (1 - plan.SecondFraction) * 200 - 199) < 1e-10);
    }
    var feet = BomGapGeometry.Plan(new(0, BomGapCut.GapFeet), -1, 1, 2, 3 / 304.8);
    Assert(feet.Decision == BomGapDecision.Split);
    Assert(Math.Abs((feet.SecondFraction - feet.FirstFraction) * 2 * 304.8 - 1) < 1e-10);
});
Check("BOM gap rejects nonfinite geometry and invalid widths without partial plans", () =>
{
    Reject(() => BomGapGeometry.Plan(new(double.NaN, 1), 0, 100, 100, 3));
    foreach (var gap in new[] { 0d, -1d, double.PositiveInfinity }) Reject(() => BomGapGeometry.Plan(new(50, gap), 0, 100, 100, 3));
    Reject(() => BomGapGeometry.Plan(new(50, 1), double.NaN, 100, 100, 3));
    Reject(() => BomGapGeometry.Plan(new(50, 1), 0, 100, 0, 3));
    Reject(() => BomGapGeometry.Plan(new(50, 1), 0, 100, double.PositiveInfinity, 3));
    Reject(() => BomGapGeometry.Plan(new(50, 1), 0, 100, 100, 0));
});
Check("BOM scope admits only native straight pipe, duct and conduit categories", () =>
{
    foreach (var category in new[] { "OST_PipeCurves", "OST_DuctCurves", "OST_Conduit" })
    {
        Assert(BomTrimScope.Includes(category));
        Assert(BomTrimScope.IncludesNativeStraight(category, true, true));
        Assert(!BomTrimScope.IncludesNativeStraight(category, true, false)); // curved: cannot even be deleted outside
        Assert(!BomTrimScope.IncludesNativeStraight(category, false, true)); // not a native run
    }
});
Check("BOM straight-only scope excludes fittings, accessories and all other categories", () =>
{
    foreach (var category in new string?[] { null, "", "OST_Walls", "OST_Floors", "OST_Roofs", "OST_Stairs", "OST_StructuralFraming",
        "OST_StructuralColumns", "OST_GenericModel", "OST_Levels", "OST_Grids", "OST_Dimensions", "OST_RvtLinks", "OST_Assemblies",
        "OST_PipeFitting", "OST_PipeAccessory", "OST_DuctFitting", "OST_DuctAccessory", "OST_ConduitFitting", "OST_FlexPipeCurves", "OST_FlexDuctCurves",
        "OST_CableTray", "OST_MechanicalEquipment", "OST_PlumbingFixtures", "OST_Sprinklers", "OST_LightingFixtures", "OST_ElectricalEquipment",
        "OST_PipeInsulations", "OST_DuctLinings", "OST_FabricationPipework", "Pipes", "Tuyauterie", "ost_pipecurves", "OST_PipeCurvesSuffix", "-2000011" })
    {
        Assert(!BomTrimScope.Includes(category));
        Assert(!BomTrimScope.IncludesNativeStraight(category, true, true));
    }
});
Check("BOM notification does not reject a completely unchanged tracked fitting", () =>
{
    var before = new BomTrimState("FamilyInstance", 10, "mesh/placement", "mesh materials", "all parameters",
        new[] { new BomTrimLink(20, "portA->endA"), new BomTrimLink(30, "portB->endB") },
        new[] { new BomTrimPort("portA", "(0,0,1)"), new BomTrimPort("portB", "(0,0,-1)") });
    var after = before with { Connections = before.Connections.Reverse().ToArray() };
    Assert(BomTrimStateCheck.Unchanged(before, after, new Dictionary<BomTrimLink, BomTrimLink>(), out _));
});
Check("BOM gap handoff replaces only the exact far port when both ends meet one fitting", () =>
{
    var near = new BomTrimLink(20, "near fittingPort->originalA");
    var far = new BomTrimLink(20, "far fittingPort->originalB");
    var replacement = far with { OwnerId = 99 };
    var before = new BomTrimState("FamilyInstance", 10, "unchanged geometry", "unchanged materials", "unchanged parameters",
        new[] { near, far }, new[] { new BomTrimPort("fittingPort", "(0,0,1)") });
    var after = before with { Connections = new[] { near, replacement } };
    var remap = new Dictionary<BomTrimLink, BomTrimLink> { [far] = replacement };
    Assert(BomTrimStateCheck.Unchanged(before, after, remap, out _));
    Assert(!BomTrimStateCheck.Unchanged(before, after, new Dictionary<BomTrimLink, BomTrimLink>(), out _));
    Assert(!BomTrimStateCheck.Unchanged(before, after with { Connections = new[] { near with { OwnerId = 99 }, replacement } }, remap, out _));
    Assert(!BomTrimStateCheck.Unchanged(before, after, new Dictionary<BomTrimLink, BomTrimLink> { [far] = replacement with { Ports = "different geometric port" } }, out _));
});
Check("BOM snapshot guard rejects moved or reshaped fittings and changed native types", () =>
{
    var before = new BomTrimState("FamilyInstance", 10, "geometry", "materials", "parameters", Array.Empty<BomTrimLink>(), Array.Empty<BomTrimPort>());
    foreach (var changed in new[] { before with { Geometry = "moved" }, before with { TypeId = 11 }, before with { RuntimeType = "DirectShape" } })
        Assert(!BomTrimStateCheck.Unchanged(before, changed, new Dictionary<BomTrimLink, BomTrimLink>(), out _));
});
Check("BOM snapshot guard preserves parameter and schedule data", () =>
{
    var before = new BomTrimState("FamilyInstance", 10, "geometry", "materials", "Mark=1;size=50", Array.Empty<BomTrimLink>(), Array.Empty<BomTrimPort>());
    Assert(!BomTrimStateCheck.Unchanged(before, before with { Parameters = "Mark=1;size=25" }, new Dictionary<BomTrimLink, BomTrimLink>(), out var reason));
    Assert(reason.Contains("Parameter/schedule"));
});
Check("BOM snapshot guard rejects disconnections, extra links and unverified state", () =>
{
    var before = new BomTrimState("FamilyInstance", 10, "geometry", "materials", "parameters",
        new[] { new BomTrimLink(20, "same port") }, new[] { new BomTrimPort("same port", "(0,0,1)") });
    Assert(!BomTrimStateCheck.Unchanged(before, before with { Connections = Array.Empty<BomTrimLink>() }, new Dictionary<BomTrimLink, BomTrimLink>(), out _));
    Assert(!BomTrimStateCheck.Unchanged(before, before with { Connections = before.Connections.Concat(before.Connections).ToArray() }, new Dictionary<BomTrimLink, BomTrimLink>(), out _));
    Assert(!BomTrimStateCheck.Unchanged(null, before, new Dictionary<BomTrimLink, BomTrimLink>(), out _));
    Assert(!BomTrimStateCheck.Unchanged(before, null, new Dictionary<BomTrimLink, BomTrimLink>(), out _));
});
Check("BOM gap never permits dropping an original outer connection", () =>
{
    var near = new BomTrimLink(20, "near port"); var far = new BomTrimLink(20, "far port");
    var before = new BomTrimState("FamilyInstance", 10, "fixed geometry", "fixed materials", "fixed parameters",
        new[] { near, far }, new[] { new BomTrimPort("near port", "(0,0,1)"), new BomTrimPort("far port", "(0,0,-1)") });
    var remap = new Dictionary<BomTrimLink, BomTrimLink> { [far] = far with { OwnerId = 99 } };
    Assert(!BomTrimStateCheck.Unchanged(before, before with { Connections = new[] { near } }, remap, out _));
    Assert(!BomTrimStateCheck.Unchanged(before, before with { Connections = new[] { far with { OwnerId = 99 } } }, remap, out _));
});
Check("BOM opaque auxiliary requires positive evidence, not just a bare uncategorized Element", () =>
{
    Assert(!BomTrimAuxiliaryCheck.Allows(new(), out _));
    Assert(!BomTrimAuxiliaryCheck.Allows(new() { AddedInThisTransaction = true, BareElement = true, EmptyIdentity = true, NoPresentation = true }, out _));
});
Check("BOM opaque auxiliary permits only a verified newly owned clone of original nonphysical metadata", () =>
{
    var verified = new BomTrimAuxiliaryEvidence
    {
        AddedInThisTransaction = true, BareElement = true, EmptyIdentity = true, NoPresentation = true,
        NoPlacement = true, NoGeometryOrMaterials = true, NoOwnDependents = true,
        MatchesOriginalDependentSchema = true, DependentOfNewRun = true, DependentOfOtherRetainedRoot = false
    };
    Assert(BomTrimAuxiliaryCheck.Allows(verified, out _));
    foreach (var bad in new[]
    {
        verified with { AddedInThisTransaction = false }, verified with { BareElement = false },
        verified with { EmptyIdentity = false }, verified with { NoPresentation = false },
        verified with { NoPlacement = false }, verified with { NoGeometryOrMaterials = false },
        verified with { NoOwnDependents = false }, verified with { MatchesOriginalDependentSchema = false },
        verified with { DependentOfNewRun = false }, verified with { DependentOfOtherRetainedRoot = true }
    }) Assert(!BomTrimAuxiliaryCheck.Allows(bad, out _));
});
Check("DuctRouteFrame validates rectangular width transport and rejects rolled or skewed 3D bends", () =>
{
    // Two parallel X-axis 400x200 rectangular ducts with horizontal width (Y) and vertical height (Z).
    var startMid = new DuctTerminalFrame(true, IsBranch: true, 400, 200, new(1, 0, 0), new(0, 1, 0));
    var endMid = new DuctTerminalFrame(true, IsBranch: true, 400, 200, new(1, 0, 0), new(0, 1, 0));

    // Horizontal 2-elbow 45° S-offset stays flat (width=400 horizontal, height=200 vertical).
    var flat45 = new RoutePoint[]
    {
        new(12441.563, 6046.529, 1000),
        new(12441.563, 2414.218, 1000),
        new(9998.438, -28.907, 1000),
        new(9998.438, -1567.689, 1000)
    };
    Assert(DuctRouteFrame.IsCompatible(startMid, endMid, flat45));

    // Vertical under-bridge (Side -Y -> Down -Z -> Across -> Up +Z -> Side -Y) keeps X width axis unrolled.
    var underBridge = new RoutePoint[]
    {
        new(10000, 6000, 1000),
        new(10000, 4400, 1000),
        new(10000, 4400, -600),
        new(10000, 0, -600),
        new(10000, 0, 1000),
        new(10000, -1600, 1000)
    };
    Assert(DuctRouteFrame.IsCompatible(startMid, endMid, underBridge));

    // Bottom takeoff (-Z) pitching straight into Side (-Y) rolls the 400x200 cross-section 90° onto its edge!
    var rolled = new RoutePoint[]
    {
        new(10000, 6000, 1000),
        new(10000, 6000, -1000),
        new(10000, -1600, -1000)
    };
    Assert(!DuctRouteFrame.IsCompatible(startMid, endMid, rolled));

    // Open-end rectangular duct rejects diagonal bend whose plane normal is skewed 45° to width & height.
    var startEnd = new DuctTerminalFrame(true, IsBranch: false, 400, 200, new(1, 0, 0), new(0, 1, 0));
    var skewed45 = new RoutePoint[]
    {
        new(0, 0, 0),
        new(1600, 0, 0),
        new(2600, 1000, 1000) // bend plane normal proportional to (0, -1, 1): neither width nor height!
    };
    Assert(!DuctRouteFrame.IsCompatible(startEnd, null, skewed45));

    // Null frames (pipes, conduits, round ducts) are always unrestricted.
    Assert(DuctRouteFrame.IsCompatible(null, null, rolled));
});
Check("400x200 parallel ducts find flat 2-elbow Only45 S-offset and signed -Z trapezoidal detours", () =>
{
    var startMid = new DuctTerminalFrame(true, IsBranch: true, 400, 200, new(1, 0, 0), new(0, 1, 0));
    var endMid = new DuctTerminalFrame(true, IsBranch: true, 400, 200, new(1, 0, 0), new(0, 1, 0));
    var pStart = new RoutePoint(12441.563, 6046.529, 1000);
    var pEnd = new RoutePoint(9998.438, -1567.689, 1000);
    var axis = new RoutePoint(1, 0, 0);
    var starts = BranchGeometry.PerpendicularDirections(axis).Select(d => new RouteTerminal(pStart, d)).ToList();
    var ends = BranchGeometry.PerpendicularDirections(axis).Select(d => new RouteTerminal(pEnd, d)).ToList();
    bool ValidRect(SuggestionOption o) => DuctRouteFrame.IsCompatible(startMid, endMid, o.Route.Points);

    // Unobstructed: Only45 finds the flat 2-elbow horizontal 45° S-offset at Z = 1000 (not a Z = -2200 dive!).
    var clear45 = SuggestionSet.Plan(starts, ends, SuggestionRanking.FewestElbows, minimumSegmentMm: 800,
        maxResults: 8, bends: SuggestionBends.Only45, startLeadMm: 1600, endLeadMm: 1600, accept: ValidRect);
    Assert(clear45.Options.Count > 0);
    Assert(clear45.Options[0].Route.Elbows == 2 && clear45.Options[0].Route.Nineties == 0);
    Assert(clear45.Options[0].Route.Points.All(p => Math.Abs(p.Z - 1000) < 1e-6));

    // Continuous overhead trunk blocking Z = 1000 AND above (+Z up to 3200) across the full X span:
    // engine dips UNDER (-Z) with twist-free rectangular routes!
    var overheadBlock = new RouteClearanceField(
        routeRadiusMm: Math.Sqrt(400 * 400 + 200 * 200) / 2,
        obstacles: Array.Empty<RouteObstacle>(),
        clearanceMm: 25,
        boxes: new[] { new RouteObstacleBox(new(0, 1500, 800), new(30000, 3500, 3200)) });

    var under90 = SuggestionSet.Plan(starts, ends, SuggestionRanking.FewestElbows, minimumSegmentMm: 800,
        maxResults: 8, clearance: overheadBlock, bends: SuggestionBends.Only90,
        startLeadMm: 1600, endLeadMm: 1600, accept: ValidRect);
    Assert(under90.Options.Count > 0);
    Assert(under90.Options.All(o => o.Route.FortyFives == 0 && ValidRect(o)));
    Assert(under90.Options[0].Route.Points.Any(p => p.Z < 1000));

    // Aligned perpendicular station across the obstacle: Only45 builds a 4-elbow -Z 45° trapezoidal under-bridge!
    var pAlignedEnd = new RoutePoint(12441.563, -1567.689, 1000);
    var alignedEnds = BranchGeometry.PerpendicularDirections(axis).Select(d => new RouteTerminal(pAlignedEnd, d)).Concat(ends).ToList();
    var under45 = SuggestionSet.Plan(starts, alignedEnds, SuggestionRanking.FewestElbows, minimumSegmentMm: 800,
        maxResults: 8, clearance: overheadBlock, bends: SuggestionBends.Only45,
        startLeadMm: 1600, endLeadMm: 1600, accept: ValidRect);
    Assert(under45.Options.Count > 0);
    Assert(under45.Options.All(o => o.Route.Nineties == 0 && o.Route.Elbows == o.Route.FortyFives && ValidRect(o)));
    Assert(under45.Options[0].Route.Elbows == 4 && under45.Options[0].Route.Points.Any(p => p.Z < 1000));
});
Check("SuggestionSet prefers horizontal side branches over vertical top/bottom dives when elbow counts tie", () =>
{
    var axis = new RoutePoint(1, 0, 0);
    var starts = BranchGeometry.PerpendicularDirections(axis).Select(d => new RouteTerminal(new(0, 0, 1000), d)).ToList();
    var ends = BranchGeometry.PerpendicularDirections(axis).Select(d => new RouteTerminal(new(1200, -3000, 1000), d)).ToList();
    var plan = SuggestionSet.Plan(starts, ends, SuggestionRanking.FewestElbows, minimumSegmentMm: 200,
        maxResults: 8, startLeadMm: 400, endLeadMm: 400);
    Assert(plan.Options.Count > 0);
    var bestStart = starts[plan.Options[0].StartIndex];
    var bestEnd = ends[plan.Options[0].EndIndex];
    Assert(Math.Abs(bestStart.Outward.Z) < 0.01 && Math.Abs(bestEnd.Outward.Z) < 0.01);
});
Check("SuggestionRouting handles rotated XY building grids while keeping axis validation strict", () =>
{
    var cos = Math.Cos(Math.PI / 6); var sin = Math.Sin(Math.PI / 6); // 30° rotated grid
    var dir = new RoutePoint(cos, sin, 0);
    var perp = new RoutePoint(-sin, cos, 0);
    var start = new RouteTerminal(new(1000, 2000, 3000), dir);
    var end = new RouteTerminal(
        new(1000 + 4000 * cos + 1800 * (-sin), 2000 + 4000 * sin + 1800 * cos, 3000),
        ViewportGeometry.Scale(dir, -1));

    var ortho = SuggestionRouting.Suggest(start, end, SuggestionStyle.Orthogonal, minimumSegmentMm: 300,
        bends: SuggestionBends.Only90, startLeadMm: 600, endLeadMm: 600);
    Assert(ortho.Count > 0 && ortho[0].Elbows == 2 && ortho[0].FortyFives == 0);

    var only45 = SuggestionRouting.Suggest(start, end, SuggestionStyle.Allow45, minimumSegmentMm: 300,
        bends: SuggestionBends.Only45, startLeadMm: 600, endLeadMm: 600);
    Assert(only45.Count > 0 && only45[0].Elbows == 2 && only45[0].Nineties == 0);

    // Rotated perpendicular 1-elbow corner (30° vs 120°) also succeeds cleanly.
    var cornerEnd = new RouteTerminal(
        new(1000 + 2500 * cos - 2500 * (-sin), 2000 + 2500 * sin - 2500 * cos, 3000),
        perp);
    var oneElbow = SuggestionRouting.Suggest(start, cornerEnd, SuggestionStyle.Orthogonal, minimumSegmentMm: 300,
        bends: SuggestionBends.Only90, startLeadMm: 600, endLeadMm: 600);
    Assert(oneElbow.Any(r => r.Elbows == 1 && r.Nineties == 1));
});
Check("conduit sweep bend fit-room and ConduitRouteRules handle Conduit with and without Fittings", () =>
{
    // Pipe fit-room is unchanged (`max(100, 2*D)`), while conduit fit-room scales by sweep bend radius.
    Assert(SuggestionFitRoom.MinimumLegMm(false, 16, 0, 0, isConduit: false) == 100);
    Assert(SuggestionFitRoom.MinimumLegMm(false, 16, 0, 0, isConduit: true) >= 250);
    var leg53 = SuggestionFitRoom.MinimumLegMm(false, 53, 0, 0, isConduit: true); // 2" conduit -> 570 mm
    Assert(leg53 == 570 && SuggestionFitRoom.TightConduitLegMm(53) < leg53);
    Assert(SuggestionFitRoom.LeadMm(leg53, isConduit: true, isEnd: true) == leg53);
    Assert(SuggestionFitRoom.LeadMm(leg53, isConduit: true, isEnd: false) > leg53);

    var withoutFittings = new ConduitTypeCapabilities(IsConduit: true, IsWithFitting: false, HasBend: true, HasUnion: false, HasTee: false);
    var withFittings = new ConduitTypeCapabilities(IsConduit: true, IsWithFitting: true, HasBend: true, HasUnion: true, HasTee: true);

    var sOpen = new RouteTerminal(new(0, 0, 0), new(1, 0, 0), AllowTurnAtTerminal: true);
    var eParallel = new RouteTerminal(new(3000, 1200, 0), new(-1, 0, 0), AllowTurnAtTerminal: true);
    bool ValidWithout(SuggestionOption o, RouteTerminal s, RouteTerminal e) =>
        ConduitRouteRules.IsCompatible(withoutFittings, true, withoutFittings, true, s.Outward, e.Outward, o.Route.Points);

    // 1) Parallel 2" `Conduit without Fittings` open ends: both Only90 and Only45 land directly on
    //    `eParallel` with a sweep elbow (0 couplings/unions needed!).
    var parallel90 = SuggestionSet.Plan(new[] { sOpen }, new[] { eParallel }, SuggestionRanking.FewestElbows, leg53,
        bends: SuggestionBends.Only90, startLeadMm: leg53, endLeadMm: leg53,
        accept: o => ValidWithout(o, sOpen, eParallel));
    Assert(parallel90.Options.Count > 0 && parallel90.Options[0].Route.Elbows == 2 && parallel90.Options[0].Route.FortyFives == 0);

    var parallel45 = SuggestionSet.Plan(new[] { sOpen }, new[] { eParallel }, SuggestionRanking.FewestElbows, leg53,
        bends: SuggestionBends.Only45, startLeadMm: leg53, endLeadMm: leg53,
        accept: o => ValidWithout(o, sOpen, eParallel));
    Assert(parallel45.Options.Count > 0 && parallel45.Options[0].Route.Elbows == 2 && parallel45.Options[0].Route.Nineties == 0);

    // 2) Full 3D X+Y+Z offset on `Conduit without Fittings`: Only90 uses 3 elbows (saves 1 fitting
    //    vs 4-elbow stub+coupling), and Only45 uses a 4-elbow double-diagonal 45° route with 0 unions!
    var e3D = new RouteTerminal(new(4000, 1200, 1600), new(-1, 0, 0), AllowTurnAtTerminal: true);
    var threeD90 = SuggestionSet.Plan(new[] { sOpen }, new[] { e3D }, SuggestionRanking.FewestElbows, leg53,
        bends: SuggestionBends.Only90, startLeadMm: leg53, endLeadMm: leg53,
        accept: o => ValidWithout(o, sOpen, e3D));
    Assert(threeD90.Options.Count > 0 && threeD90.Options[0].Route.Elbows == 3 && threeD90.Options[0].Route.FortyFives == 0);

    var threeD45 = SuggestionSet.Plan(new[] { sOpen }, new[] { e3D }, SuggestionRanking.FewestElbows, leg53,
        bends: SuggestionBends.Only45, startLeadMm: leg53, endLeadMm: leg53,
        accept: o => ValidWithout(o, sOpen, e3D));
    Assert(threeD45.Options.Count > 0 && threeD45.Options[0].Route.Elbows == 4 && threeD45.Options[0].Route.Nineties == 0);

    // 3) Collinear open ends: `Conduit with Fittings` (`HasUnion == true`) takes the 0-elbow coupling
    //    join, whereas `Conduit without Fittings` (`HasUnion == false`) rejects the doomed coupling and
    //    proposes a zero-union 4-elbow saddle landing with a sweep bend on the target open end.
    var eCollinear = new RouteTerminal(new(3000, 0, 0), new(-1, 0, 0), AllowTurnAtTerminal: true);
    var withUnion = SuggestionSet.Plan(new[] { sOpen }, new[] { eCollinear }, SuggestionRanking.FewestElbows, leg53,
        startLeadMm: leg53, endLeadMm: leg53,
        accept: o => ConduitRouteRules.IsCompatible(withFittings, true, withFittings, true, sOpen.Outward, eCollinear.Outward, o.Route.Points));
    Assert(withUnion.Options.Count > 0 && withUnion.Options[0].Route.Elbows == 0);

    var noUnion = SuggestionSet.Plan(new[] { sOpen }, new[] { eCollinear }, SuggestionRanking.FewestElbows, leg53,
        startLeadMm: leg53, endLeadMm: leg53,
        accept: o => ValidWithout(o, sOpen, eCollinear));
    Assert(noUnion.Options.Count > 0 && noUnion.Options[0].Route.Elbows == 4);

    // 4) Middle tee requires `HasTee == true`.
    Assert(!ConduitRouteRules.IsCompatible(withoutFittings, startIsEnd: false, withoutFittings, endIsEnd: true,
        new(0, 1, 0), new(-1, 0, 0), new RoutePoint[] { new(0, 0, 0), new(0, 1000, 0), new(2000, 1000, 0) }));
    Assert(ConduitRouteRules.IsCompatible(withFittings, startIsEnd: false, withFittings, endIsEnd: true,
        new(0, 1, 0), new(-1, 0, 0), new RoutePoint[] { new(0, 0, 0), new(0, 1000, 0), new(2000, 1000, 0) }));
});
Check("ViewCube face orientations automatically select face-on working planes without disturbing isometric views", () =>
{
    var top = new RoutePoint(0, 0, 1);
    var bottom = new RoutePoint(0, 0, -1);
    var front = new RoutePoint(0, -1, 0);
    var back = new RoutePoint(0, 1, 0);
    var right = new RoutePoint(1, 0, 0);
    var left = new RoutePoint(-1, 0, 0);
    var iso = new RoutePoint(1, -1, 1);

    // Every ViewCube face switches an edge-on plane to its exact face-on working plane:
    Assert(ViewportPlanes.BestFacingPlane(top, ViewportPlane.XZ) == ViewportPlane.XY);
    Assert(ViewportPlanes.BestFacingPlane(bottom, ViewportPlane.YZ) == ViewportPlane.XY);
    Assert(ViewportPlanes.BestFacingPlane(front, ViewportPlane.XY) == ViewportPlane.XZ);
    Assert(ViewportPlanes.BestFacingPlane(back, ViewportPlane.YZ) == ViewportPlane.XZ);
    Assert(ViewportPlanes.BestFacingPlane(right, ViewportPlane.XY) == ViewportPlane.YZ);
    Assert(ViewportPlanes.BestFacingPlane(left, ViewportPlane.XZ) == ViewportPlane.YZ);

    // Isometric views keep any chosen plane untouched (primary, diagonal, or sloped):
    foreach (var plane in new[] { ViewportPlane.XY, ViewportPlane.XZ, ViewportPlane.YZ })
    {
        Assert(!ViewportPlanes.IsEdgeOn(plane, iso));
        Assert(ViewportPlanes.BestFacingPlane(iso, plane) == plane);
    }

    // End-to-end ViewCube face switching during an active route draft (Top -> Front -> Right -> Bottom -> Isometric):
    var draft = new ViewportRouteDraft(new(0, 0, 1800), null, 3);
    Assert(!draft.EnsureFacingPlane(top, out var selected) && selected == ViewportPlane.XY);
    draft.Accept(draft.Constrain(new(2000, 0, 1800)));

    // Snap ViewCube to FRONT: XY is edge-on -> auto-switches to XZ and projects cleanly.
    Assert(draft.EnsureFacingPlane(front, out selected) && selected == ViewportPlane.XZ && draft.Plane == ViewportPlane.XZ);
    Assert(ViewportGeometry.TryProject(new ScreenPosition(500, 250), new ScreenBounds(0, 0, 1000, 1000),
        new(1000, 0, 1000), new(3000, 0, 3000), new(1, 0, 0), new(0, 0, 1), front,
        draft.Anchor, draft.Plane, out var frontHit, out _));
    draft.Accept(draft.Constrain(frontHit));

    // Snap ViewCube to RIGHT: XZ is edge-on -> auto-switches to YZ and projects cleanly.
    Assert(draft.EnsureFacingPlane(right, out selected) && selected == ViewportPlane.YZ && draft.Plane == ViewportPlane.YZ);
    Assert(ViewportGeometry.TryProject(new ScreenPosition(750, 500), new ScreenBounds(0, 0, 1000, 1000),
        new(0, -1000, 1500), new(0, 1000, 3500), new(0, 1, 0), new(0, 0, 1), right,
        draft.Anchor, draft.Plane, out var rightHit, out _));
    draft.Accept(draft.Constrain(rightHit));

    // Orbit slightly to Isometric while on YZ -> preserves YZ!
    Assert(!draft.EnsureFacingPlane(iso, out selected) && selected == ViewportPlane.YZ && draft.Plane == ViewportPlane.YZ);

    // Snap ViewCube to BOTTOM: YZ is edge-on -> auto-switches back to XY.
    Assert(draft.EnsureFacingPlane(bottom, out selected) && selected == ViewportPlane.XY && draft.Plane == ViewportPlane.XY);

    // Compass shortcuts adapt to flat ViewCube faces (Tab+E in Top uses XY; Tab+U in Right uses YZ;
    // orbiting onto Top while Up is locked clears the dead-on lock and lands on XY):
    draft.CyclePlane(false, 1000);
    Assert(draft.TryLetter('E', 1050, top) && draft.Compass.Direction == CompassDirection.East && draft.Plane == ViewportPlane.XY);
    draft.CyclePlane(false, 2000);
    Assert(draft.TryLetter('U', 2050, right) && draft.Compass.Direction == CompassDirection.Up && draft.Plane == ViewportPlane.YZ);
    Assert(draft.EnsureFacingPlane(top, out selected) && selected == ViewportPlane.XY && draft.Compass.Direction is null);

    // Starting New route on Front/Right draws the pre-anchor grid & cross flat on XZ/YZ and Undo restores initialPlane:
    var frontStart = new ViewportRouteDraft(new(1000, 500, 2800), null, 3, awaitingAnchor: true, initialPlane: ViewportPlane.XZ);
    var anchorLines = ViewportGeometry.BuildAnchorPreview(frontStart.Anchor, new(1250, 500, 3050), true, 500, frontStart.Plane);
    // The XZ guide grid and cursor cross lie in the Y = 500 plane; the anchor cross is 3D by design.
    var flat = anchorLines.Where(l => l.Ink != PreviewInk.Anchor).ToList();
    Assert(anchorLines.Count == 23 && flat.All(l => Math.Abs(l.A.Y - 500) < 1e-8 && Math.Abs(l.B.Y - 500) < 1e-8));
    frontStart.Accept(new(1250, 500, 3050));
    frontStart.SelectPlane(ViewportPlane.YZ);
    frontStart.Undo();
    Assert(frontStart.AwaitingAnchor && frontStart.Plane == ViewportPlane.XZ);
});
Check("elbow diagnostics preserve measured bend angles", () =>
{
    Assert(RouteFeasibility.FormatBendAngle(22.5) == "22.5°");
    Assert(RouteFeasibility.FormatBendAngle(45) == "45°");
    Assert(RouteFeasibility.FormatBendAngle(60) == "60°");
    Assert(RouteFeasibility.FormatBendAngle(70) == "70°");
    Assert(RouteFeasibility.FormatBendAngle(90) == "90°");

    var previous = CultureInfo.CurrentCulture;
    try
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        Assert(RouteFeasibility.FormatBendAngle(22.5) == "22.5°");
    }
    finally
    {
        CultureInfo.CurrentCulture = previous;
    }

    Reject(() => RouteFeasibility.FormatBendAngle(double.NaN));
    Reject(() => RouteFeasibility.FormatBendAngle(double.PositiveInfinity));
    Reject(() => RouteFeasibility.FormatBendAngle(-1));
    Reject(() => RouteFeasibility.FormatBendAngle(181));
});
// Size-aware feasibility regression tests.
// Verify that mixed-size routes preserve correct clearance warnings,
// straight transitions, original segment indices, and uniform-size behavior.
Check("size-aware feasibility handles consecutive straight size transitions", () =>
{
    var points = new RoutePoint[]
    {
        new(0, 0, 0),
        new(1000, 0, 0),
        new(2000, 0, 0),
        new(3000, 0, 0)
    };

    var sizes = new[]
    {
        RouteSizeSpec.Round(200),
        RouteSizeSpec.Round(100),
        RouteSizeSpec.Round(50)
    };

    var context = new RouteFeasibilityContext(
        CategoryName: "pipe",
        IsPipe: true,
        IsConduit: false,
        IsRectangularDuct: false,
        DiameterMm: 50,
        WidthMm: 0,
        HeightMm: 0,
        MinimumCurveMm: 3);

    var prepared = SizedRouteGeometry.Normalize(points, sizes, 3);

    Assert(prepared.Points.Count == 4);
    Assert(prepared.Sizes.Count == 3);

    Assert(prepared.Sizes[0] == RouteSizeSpec.Round(200));
    Assert(prepared.Sizes[1] == RouteSizeSpec.Round(100));
    Assert(prepared.Sizes[2] == RouteSizeSpec.Round(50));

    var result = RouteFeasibility.Evaluate(points, sizes, context);

    Assert(result.Severity == RoutePreviewSeverity.Ok);
    Assert(result.FlaggedSegments.Count == 0);

    Console.WriteLine(
        $"Consecutive straight transitions: {result.Severity}");
});
Check("size-aware feasibility preserves uniform-size compatibility", () =>
{
    var points = new RoutePoint[]
    {
        new(0, 0, 0),
        new(1000, 0, 0),
        new(1000, 100, 0),
        new(2000, 100, 0)
    };

    var context = new RouteFeasibilityContext(
        CategoryName: "pipe",
        IsPipe: true,
        IsConduit: false,
        IsRectangularDuct: false,
        DiameterMm: 200,
        WidthMm: 0,
        HeightMm: 0,
        MinimumCurveMm: 3);

    var sizes = new[]
    {
        RouteSizeSpec.Round(200),
        RouteSizeSpec.Round(200),
        RouteSizeSpec.Round(200)
    };

    var original = RouteFeasibility.Evaluate(points, context);
    var sizeAware = RouteFeasibility.Evaluate(points, sizes, context);

    Assert(original.Severity == sizeAware.Severity);
    Assert(original.Message == sizeAware.Message);
    Assert(original.FlaggedSegments.SequenceEqual(sizeAware.FlaggedSegments));

    // Verify that the compatibility comparison includes an actual warning.
    Assert(original.Severity == RoutePreviewSeverity.SoftWarning);
    Assert(original.FlaggedSegments.Contains(1));

    // Also compare behavior for a hard-blocked route.
    var invalidPoints = new RoutePoint[]
    {
        new(0, 0, 0),
        new(1000, 0, 0),
        new(500, 0, 0)
    };

    var invalidSizes = new[]
    {
        RouteSizeSpec.Round(200),
        RouteSizeSpec.Round(200)
    };

    var originalInvalid = RouteFeasibility.Evaluate(
        invalidPoints,
        context);

    var sizeAwareInvalid = RouteFeasibility.Evaluate(
        invalidPoints,
        invalidSizes,
        context);

    Assert(originalInvalid.Severity == RoutePreviewSeverity.HardBlock);
    Assert(originalInvalid.Severity == sizeAwareInvalid.Severity);
    Assert(originalInvalid.Message == sizeAwareInvalid.Message);
    Assert(originalInvalid.FlaggedSegments.SequenceEqual(
        sizeAwareInvalid.FlaggedSegments));
});
Check("mixed-size feasibility preserves warning indices after collinear merging", () =>
{
    var points = new RoutePoint[]
    {
        new(0, 0, 0),
        new(500, 0, 0),
        new(1000, 0, 0),
        new(1000, 100, 0),
        new(2000, 100, 0),
        new(3000, 100, 0)
    };

    var sizes = new[]
    {
        RouteSizeSpec.Round(200),
        RouteSizeSpec.Round(200),
        RouteSizeSpec.Round(200),
        RouteSizeSpec.Round(200),
        RouteSizeSpec.Round(50)
    };

    var context = new RouteFeasibilityContext(
        CategoryName: "pipe",
        IsPipe: true,
        IsConduit: false,
        IsRectangularDuct: false,
        DiameterMm: 50,
        WidthMm: 0,
        HeightMm: 0,
        MinimumCurveMm: 3);

    var result = RouteFeasibility.Evaluate(points, sizes, context);

    Assert(result.Severity == RoutePreviewSeverity.SoftWarning);

    // The 100 mm DN200 segment is original segment index 2.
    Assert(result.FlaggedSegments.Contains(2));

    // Earlier collinear DN200 segments should not be falsely flagged.
    Assert(!result.FlaggedSegments.Contains(0));
    Assert(!result.FlaggedSegments.Contains(1));

    Console.WriteLine(
        $"Mixed-size merged warning indices: " +
        $"{string.Join(", ", result.FlaggedSegments)}");
});
Check("size-aware feasibility rejects invalid segment sizes", () =>
{
    var points = new RoutePoint[]
    {
        new(0, 0, 0),
        new(1000, 0, 0),
        new(2000, 0, 0)
    };

    var context = new RouteFeasibilityContext(
        CategoryName: "pipe",
        IsPipe: true,
        IsConduit: false,
        IsRectangularDuct: false,
        DiameterMm: 50,
        WidthMm: 0,
        HeightMm: 0,
        MinimumCurveMm: 3);

    var valid = RouteSizeSpec.Round(50);

    // Every route segment must have exactly one corresponding size.
    Reject(() => RouteFeasibility.Evaluate(
        points,
        new[] { valid },
        context));

    Reject(() => RouteFeasibility.Evaluate(
        points,
        new[] { valid, valid, valid },
        context));

    // Invalid round dimensions must be rejected.
    Reject(() => RouteFeasibility.Evaluate(
        points,
        new[] { RouteSizeSpec.Round(0), valid },
        context));

    Reject(() => RouteFeasibility.Evaluate(
        points,
        new[] { RouteSizeSpec.Round(-50), valid },
        context));

    Reject(() => RouteFeasibility.Evaluate(
        points,
        new[] { RouteSizeSpec.Round(double.NaN), valid },
        context));

    Reject(() => RouteFeasibility.Evaluate(
        points,
        new[] { RouteSizeSpec.Round(double.PositiveInfinity), valid },
        context));

    // Pipe segments must have round profiles.
    Reject(() => RouteFeasibility.Evaluate(
        points,
        new[] { RouteSizeSpec.Rectangular(200, 100), valid },
        context));
});

Check("mixed-size straight transition does not create false elbow warnings", () =>
{
    var points = new RoutePoint[]
    {
        new(0, 0, 0),
        new(1000, 0, 0),
        new(2000, 0, 0)
    };

    var sizes = new[]
    {
        RouteSizeSpec.Round(200),
        RouteSizeSpec.Round(50)
    };

    var context = new RouteFeasibilityContext(
        CategoryName: "pipe",
        IsPipe: true,
        IsConduit: false,
        IsRectangularDuct: false,
        DiameterMm: 50,
        WidthMm: 0,
        HeightMm: 0,
        MinimumCurveMm: 3);

    // The size transition must remain a separate segment boundary.
    var prepared = SizedRouteGeometry.Normalize(points, sizes, 3);

    Assert(prepared.Points.Count == 3);
    Assert(prepared.Sizes.Count == 2);

    Assert(prepared.Sizes[0] == RouteSizeSpec.Round(200));
    Assert(prepared.Sizes[1] == RouteSizeSpec.Round(50));

    // A straight transition should not be counted as an elbow.
var result = RouteFeasibility.Evaluate(points, sizes, context);

Console.WriteLine(
    $"Straight transition severity: {result.Severity}");

Console.WriteLine(
    $"Straight transition message: {result.Message}");

Console.WriteLine(
    $"Straight transition flagged segments: " +
    $"{string.Join(", ", result.FlaggedSegments)}");

Assert(result.Severity == RoutePreviewSeverity.Ok);
Assert(result.FlaggedSegments.Count == 0);

    Console.WriteLine(
        $"Straight DN200-to-DN50 transition: {result.Severity}");
});
Check("mixed-size feasibility preserves earlier DN200 clearance warnings", () =>
{
    var points = new RoutePoint[]
    {
        new(0, 0, 0),
        new(1000, 0, 0),
        new(1000, 100, 0),
        new(2000, 100, 0),
        new(3000, 100, 0)
    };

    var largeSize = RouteSizeSpec.Round(200);
    var smallSize = RouteSizeSpec.Round(50);

    var context = new RouteFeasibilityContext(
        CategoryName: "pipe",
        IsPipe: true,
        IsConduit: false,
        IsRectangularDuct: false,
        DiameterMm: 50,
        WidthMm: 0,
        HeightMm: 0,
        MinimumCurveMm: 3);

    // Scenario A: all legs are DN200.
    // The 100 mm segment must produce a clearance warning.
    var uniformLarge = RouteFeasibility.Evaluate(
        points,
        new[]
        {
            largeSize,
            largeSize,
            largeSize,
            largeSize
        },
        context);

    Assert(uniformLarge.Severity == RoutePreviewSeverity.SoftWarning);
    Assert(uniformLarge.FlaggedSegments.Contains(1));

    // Scenario B: the final leg changes to DN50.
    // The earlier DN200 clearance warning must remain.
    var mixed = RouteFeasibility.Evaluate(
        points,
        new[]
        {
            largeSize,
            largeSize,
            largeSize,
            smallSize
        },
        context);

    Assert(mixed.Severity == RoutePreviewSeverity.SoftWarning);
    Assert(mixed.FlaggedSegments.Contains(1));

    // Scenario C: all legs are DN50.
    // The same 100 mm segment has sufficient estimated clearance.
    var uniformSmall = RouteFeasibility.Evaluate(
        points,
        new[]
        {
            smallSize,
            smallSize,
            smallSize,
            smallSize
        },
        context);

    Assert(uniformSmall.Severity == RoutePreviewSeverity.Ok);
    Assert(!uniformSmall.FlaggedSegments.Contains(1));

    Console.WriteLine(
        $"Size-aware uniform DN200: {uniformLarge.Severity}");

    Console.WriteLine(
        $"Size-aware mixed DN200/DN50: {mixed.Severity}");

    Console.WriteLine(
        $"Size-aware uniform DN50: {uniformSmall.Severity}");
});
Check("RouteFeasibility hard-blocks impossible Revit fittings/turns and soft-warns tight legs without blocking clicks", () =>
{
    var pipeCtx = new RouteFeasibilityContext(
        CategoryName: "pipe", IsPipe: true, IsConduit: false, IsRectangularDuct: false,
        DiameterMm: 100, WidthMm: 0, HeightMm: 0, MinimumCurveMm: 3,
        StartKind: RouteStartKind.ExtendableOpenEnd, StartOutward: new(1, 0, 0));

    // Normal 250 mm+ snapped legs are completely valid (Ok):
    var normal = RouteFeasibility.Evaluate(
        new RoutePoint[] { new(0, 0, 0), new(500, 0, 0), new(500, 500, 0) }, pipeCtx);
    Assert(normal.Severity == RoutePreviewSeverity.Ok && normal.FlaggedSegments.Count == 0);

    // 1) Acute 135° hairpin turn is HardBlocked (bright red, not clickable):
    var hairpin = RouteFeasibility.Evaluate(
        new RoutePoint[] { new(0, 0, 0), new(1000, 0, 0), new(500, 500, 0) }, pipeCtx);
    Assert(hairpin.Severity == RoutePreviewSeverity.HardBlock && hairpin.FlaggedSegments.SequenceEqual(new[] { 0, 1 }));

    // 2) Missing elbow rule: straight open-end lengthening stays Ok, while turning is HardBlocked:
    var noElbowCtx = pipeCtx with { HasElbowRule = false };
    Assert(RouteFeasibility.Evaluate(new RoutePoint[] { new(0, 0, 0), new(800, 0, 0) }, noElbowCtx).Severity == RoutePreviewSeverity.Ok);
    Assert(RouteFeasibility.Evaluate(new RoutePoint[] { new(0, 0, 0), new(0, 800, 0) }, noElbowCtx).Severity == RoutePreviewSeverity.HardBlock);

    // 3) Missing union on 2-point straight bridge between two open ends (e.g. Conduit without Fittings):
    var noUnionConduit = new RouteFeasibilityContext(
        CategoryName: "conduit", IsPipe: false, IsConduit: true, IsRectangularDuct: false,
        DiameterMm: 53, WidthMm: 0, HeightMm: 0, MinimumCurveMm: 3,
        HasElbowRule: true, HasUnionRule: false, HasSourceJunctionRule: false,
        StartKind: RouteStartKind.ExtendableOpenEnd, StartOutward: new(1, 0, 0),
        EndKind: RouteEndKind.OpenEnd, EndOutward: new(-1, 0, 0), EndHasUnionRule: false);
    Assert(RouteFeasibility.Evaluate(new RoutePoint[] { new(0, 0, 0), new(2000, 0, 0) }, noUnionConduit).Severity == RoutePreviewSeverity.HardBlock);

    // 4) Rectangular duct 600x200: diagonal corner twist is HardBlocked, while easy-way (Height=200)
    //    vs hard-way (Width=600) bends use the true in-plane dimension for fit-room warnings!
    var rectStart = new DuctTerminalFrame(true, false, 600, 200, new(1, 0, 0), new(0, 1, 0));
    var rectCtx = new RouteFeasibilityContext(
        CategoryName: "duct", IsPipe: false, IsConduit: false, IsRectangularDuct: true,
        DiameterMm: 600, WidthMm: 600, HeightMm: 200, MinimumCurveMm: 3,
        StartKind: RouteStartKind.ExtendableOpenEnd, StartOutward: new(1, 0, 0), StartDuctFrame: rectStart);
    var twisted = RouteFeasibility.Evaluate(new RoutePoint[] { new(0, 0, 0), new(500, 500, 500) }, rectCtx);
    Assert(twisted.Severity == RoutePreviewSeverity.HardBlock);

    // Easy-way 500 mm vertical riser (bends in 200 mm height plane -> ~340 mm needed) is Ok:
    var easyRiser = RouteFeasibility.Evaluate(
        new RoutePoint[] { new(0, 0, 0), new(1200, 0, 0), new(1200, 0, 500), new(2400, 0, 500) }, rectCtx);
    Assert(easyRiser.Severity == RoutePreviewSeverity.Ok);
    // Hard-way 500 mm flat XY jog (bends in 600 mm width plane -> ~1020 mm needed) triggers SoftWarning on segment 1:
    var hardJog = RouteFeasibility.Evaluate(
        new RoutePoint[] { new(0, 0, 0), new(1200, 0, 0), new(1200, 500, 0), new(2400, 500, 0) }, rectCtx);
    Assert(hardJog.Severity == RoutePreviewSeverity.SoftWarning && hardJog.FlaggedSegments.Contains(1));

    // 5) Squeezing a previous leg when hovering a second 90° turn flags the squeezed previous segment (including collinear spans):
    //    First leg turning 90° out of open DN100 end: 120 mm is Ok for ONE elbow (~85 mm),
    //    but adding a second 90° elbow at (0, 120, 0) squeezes segment 0+1 between TWO elbows (~170 mm needed)!
    var oneTurn120 = RouteFeasibility.Evaluate(new RoutePoint[] { new(0, 0, 0), new(0, 60, 0), new(0, 120, 0) }, pipeCtx);
    Assert(oneTurn120.Severity == RoutePreviewSeverity.Ok);
    var squeezed = RouteFeasibility.Evaluate(new RoutePoint[] { new(0, 0, 0), new(0, 60, 0), new(0, 120, 0), new(800, 120, 0) }, pipeCtx);
    Assert(squeezed.Severity == RoutePreviewSeverity.SoftWarning && squeezed.FlaggedSegments.SequenceEqual(new[] { 0, 1 }));

    // 6) Conduit sweep tangent: 250 mm between two 45° sweeps on 53 mm conduit is Ok (~208 mm needed),
    //    while 250 mm between two 90° sweeps on 53 mm conduit triggers SoftWarning (~487 mm needed):
    var conduitCtx = new RouteFeasibilityContext(
        CategoryName: "conduit", IsPipe: false, IsConduit: true, IsRectangularDuct: false,
        DiameterMm: 53, WidthMm: 0, HeightMm: 0, MinimumCurveMm: 3);
    var s = 250 / Math.Sqrt(2);
    var ok45 = RouteFeasibility.Evaluate(
        new RoutePoint[] { new(0, 0, 0), new(1000, 0, 0), new(1000 + s, s, 0), new(2000 + s, s, 0) }, conduitCtx);
    Assert(ok45.Severity == RoutePreviewSeverity.Ok);
    var tight90 = RouteFeasibility.Evaluate(
        new RoutePoint[] { new(0, 0, 0), new(1000, 0, 0), new(1000, 250, 0), new(2000, 250, 0) }, conduitCtx);
    Assert(tight90.Severity == RoutePreviewSeverity.SoftWarning && tight90.FlaggedSegments.SequenceEqual(new[] { 1 }));

    // 7) Off-angle Free-mode bend: 30° warns on pipe (not 22.5°/45°/60°/90°) while 30° is standard on conduit:
    var rad30 = Math.PI / 6;
    var pts30 = new RoutePoint[] { new(0, 0, 0), new(1000, 0, 0), new(1000 + 1000 * Math.Cos(rad30), 1000 * Math.Sin(rad30), 0) };
    Assert(RouteFeasibility.Evaluate(pts30, pipeCtx).Severity == RoutePreviewSeverity.SoftWarning);
    Assert(RouteFeasibility.Evaluate(pts30, conduitCtx).Severity == RoutePreviewSeverity.Ok);
});
Check("BuildPreview and RouteCommitFeedback highlight soft-warned legs and rolled-back Create corners in red", () =>
{
    var pts = new RoutePoint[] { new(0, 0, 0), new(500, 0, 0), new(500, 120, 0), new(1200, 120, 0) };
    var warnLines = ViewportGeometry.BuildPreview(pts, new(1200, 200, 0), true, ViewportPlane.XY, 100, 500,
        candidateInk: PreviewInk.Warning, warningSegments: new HashSet<int> { 1 });
    Assert(warnLines.Any(l => l.Ink == PreviewInk.Warning && l.A == new RoutePoint(500, 0, 0) && l.B == new RoutePoint(500, 120, 0)));
    Assert(warnLines.Any(l => l.Ink == PreviewInk.Warning && l.A == new RoutePoint(1200, 120, 0) && l.B == new RoutePoint(1200, 200, 0)));
    Assert(warnLines.Any(l => l.Ink == PreviewInk.Route && l.A == new RoutePoint(0, 0, 0) && l.B == new RoutePoint(500, 0, 0)));

    var feedback = new RouteCommitFeedback();
    var badCorner = new RoutePoint(500, 120, 0);
    feedback.Reject(new RouteBuildException("Elbow failed", badCorner), "ctx");
    Assert(feedback.FailedPointMm == badCorner);
    var failedSegs = RouteFeasibility.FindSegmentsTouchingPoint(pts, badCorner);
    Assert(failedSegs.SetEquals(new[] { 1, 2 }));
    var failLines = ViewportGeometry.BuildPreview(pts, null, false, ViewportPlane.XY, 100, 500,
        invalidSegments: failedSegs, failedCorner: feedback.FailedPointMm);
    Assert(failLines.Any(l => l.Ink == PreviewInk.Invalid && l.A == new RoutePoint(500, 0, 0) && l.B == new RoutePoint(500, 120, 0)));
    Assert(failLines.Any(l => l.Ink == PreviewInk.Invalid && l.A == new RoutePoint(500, 120, 0) && l.B == new RoutePoint(1200, 120, 0)));
    feedback.Clear();
    Assert(feedback.FailedPointMm is null);
});

Check("3D size fields use invariant millimetres for pipes, round ducts and W/H ducts", () =>
{
    var previous = CultureInfo.CurrentCulture;
    try
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        var round = RouteSizeSpec.Round(100);
        Assert(RouteSizeInput.From(round) == new RouteSizeInput("100"));
        var changed = new RouteSizeInput(" 125.5 ").Read(round);
        Assert(changed == RouteSizeSpec.Round(125.5) && RouteSizeInput.From(changed).Display == "Ø125.5");
        Assert(changed.GuideDiameterMm == 125.5 && changed.AnnotationRadiusMm == 62.75);
        var duct = RouteSizeSpec.Rectangular(400.25, 200.123456789);
        var fields = RouteSizeInput.From(duct);
        Assert(fields.Display == "400.25 × 200.123457");
        Assert((fields with { First = "600" }).Read(duct) == RouteSizeSpec.Rectangular(600, duct.HeightMm));
        Assert(new RouteSizeInput("1", "10000").Read(duct) == RouteSizeSpec.Rectangular(1, 10000));
    }
    finally { CultureInfo.CurrentCulture = previous; }
});
Check("3D size edits reject invalid, incomplete and wrong-profile inputs atomically", () =>
{
    var round = RouteSizeSpec.Round(80);
    var duct = RouteSizeSpec.Rectangular(400, 200);
    foreach (var text in new[] { "", "  ", "0", "-50", "0.99", "10000.01", "NaN", "Infinity", "1e999", "1,5", "80 mm" })
    {
        Reject(() => new RouteSizeInput(text).Read(round));
        Reject(() => new RouteSizeInput(text, "500").Read(duct));
        Reject(() => new RouteSizeInput("600", text).Read(duct));
    }
    Reject(() => new RouteSizeInput("300").Read(duct));
    Reject(() => new RouteSizeInput("300", "100").Read(round));
});
Check("3D duct size changes scale the draft, cursor guide and label offset without changing the path", () =>
{
    var draft = new ViewportRouteDraft(new(0, 0, 0), null, 3);
    draft.Accept(new(1000, 0, 0)); draft.SelectPlane(ViewportPlane.XZ); draft.SetSnap(100);
    var before = draft.Points.ToArray();
    var size = new RouteSizeInput("300", "400").Read(RouteSizeSpec.Rectangular(200, 100));
    Assert(size.GuideDiameterMm == 400 && size.AnnotationRadiusMm == 250);
    var lines = ViewportGeometry.BuildPreview(draft.Points, new(2000, 0, 0), true, draft.Plane, size.GuideDiameterMm, 500);
    foreach (var ink in new[] { PreviewInk.Route, PreviewInk.Candidate })
        Assert(lines.Where(l => l.Ink == ink).Max(l => Math.Abs(l.A.Y)) == 200);
    Assert(draft.Points.SequenceEqual(before) && draft.Plane == ViewportPlane.XZ && draft.SnapMm == 100);
});
Check("resizing a draft from an open end needs a straight start and never changes the picked size", () =>
{
    foreach (var (original, requested) in new[]
    {
        (RouteSizeSpec.Round(100), RouteSizeSpec.Round(65)),
        (RouteSizeSpec.Round(200), RouteSizeSpec.Round(250)),
        (RouteSizeSpec.Rectangular(600, 300), RouteSizeSpec.Rectangular(400, 250))
    })
    {
        var start = new OpenEndSizing(original);
        Reject(() => start.SetRouteSize(requested, startsStraight: false));
        Assert(!start.RequiresTransition && start.Route == original);
        start.SetRouteSize(requested, startsStraight: true);
        Assert(start.RequiresTransition && start.Route == requested && start.Original == original);
        start.ValidateDirection(StartFittingKind.Union);
        Reject(() => start.ValidateDirection(StartFittingKind.Elbow));
        Reject(() => start.SetRouteSize(RouteSizeSpec.Round(double.NaN), startsStraight: true));
        Reject(() => start.SetRouteSize(original.IsRound ? RouteSizeSpec.Rectangular(200, 100) : RouteSizeSpec.Round(200), true));
        Assert(start.Route == requested && start.Original == original);
        start.SetRouteSize(original, startsStraight: true);
        Assert(!start.RequiresTransition && start.Route == original);
        start.ValidateDirection(StartFittingKind.Elbow);
    }
});
Check("3D preview flags a straight source transition, not a union, and blocks a turn plus size change", () =>
{
    var ctx = new RouteFeasibilityContext("pipe", true, false, false, 65, 0, 0, 3,
        HasUnionRule: false, StartKind: RouteStartKind.ExtendableOpenEnd, StartOutward: new RoutePoint(1, 0, 0),
        EndKind: RouteEndKind.OpenEnd, EndOutward: new RoutePoint(-1, 0, 0), StartNeedsTransition: true);
    var points = new RoutePoint[] { new(0, 0, 0), new(2000, 0, 0) };
    var report = RouteFeasibility.Evaluate(points, ctx);
    Assert(report.Severity == RoutePreviewSeverity.SoftWarning && report.Message.Contains("reducer"));
    Assert(report.FlaggedSegments.SequenceEqual(new[] { 0 }));
    Assert(RouteFeasibility.Evaluate(points, ctx with { StartNeedsTransition = false }).Severity == RoutePreviewSeverity.HardBlock);
    var duct = ctx with { CategoryName = "duct", IsPipe = false, EndKind = RouteEndKind.None, EndOutward = null };
    Assert(RouteFeasibility.Evaluate(points, duct).Message.Contains("duct transition"));
    Assert(RouteFeasibility.Evaluate(points, duct with { StartNeedsTransition = false }).Severity == RoutePreviewSeverity.Ok);
    var turn = RouteFeasibility.Evaluate(new RoutePoint[] { new(0, 0, 0), new(0, 2000, 0) }, duct);
    Assert(turn.Severity == RoutePreviewSeverity.HardBlock && turn.Message.Contains("straight first segment"));
});

Check("a pipe tee or turned pipe end may change size; only ducts must still start straight", () =>
{
    var tee = new RouteFeasibilityContext("pipe", true, false, false, 50, 0, 0, 3,
        StartKind: RouteStartKind.BranchTeeOrTap, StartNeedsTransition: true, StartReducerLegMm: 525);
    RouteFeasibilityResult Leg(double mm, RouteFeasibilityContext ctx) => RouteFeasibility.Evaluate(new RoutePoint[] { new(0, 0, 0), new(0, mm, 0) }, ctx);
    var roomy = Leg(1500, tee);
    Assert(roomy.Severity == RoutePreviewSeverity.SoftWarning && roomy.Message == "A pipe reducer is required at the start.");
    Assert(roomy.FlaggedSegments.SequenceEqual(new[] { 0 }));
    var tight = Leg(300, tee); // clickable: Revit's own reducing tee may still fit
    Assert(tight.Severity == RoutePreviewSeverity.SoftWarning && tight.Message.Contains("300 mm") && tight.Message.Contains("525 mm"));
    Assert(Leg(1500, tee with { StartNeedsTransition = false }).Severity == RoutePreviewSeverity.Ok);

    var end = tee with { StartKind = RouteStartKind.ExtendableOpenEnd, StartOutward = new RoutePoint(1, 0, 0) };
    Assert(Leg(1500, end).Severity == RoutePreviewSeverity.SoftWarning && Leg(1500, end).Message.Contains("reducer"));
    Assert(Leg(1500, end with { HasElbowRule = false }).Severity == RoutePreviewSeverity.HardBlock);
    // Neither straight nor a turn any elbow can make.
    var skewed = RouteFeasibility.Evaluate(new RoutePoint[] { new(0, 0, 0), new(1500, 5, 0) }, end);
    Assert(skewed.Severity == RoutePreviewSeverity.HardBlock && skewed.Message.Contains("straight first segment"));
    var duct = Leg(1500, end with { CategoryName = "duct", IsPipe = false, StartReducerLegMm = 0 });
    Assert(duct.Severity == RoutePreviewSeverity.HardBlock && duct.Message.Contains("straight first segment"));
});

Check("SizeTransition plans pipe reducers for diameter changes (CHWP/piping)", () =>
{
    var route = RouteSizeSpec.Round(200);
    var target = RouteSizeSpec.Round(150);
    var plan = SizeTransition.Plan(isPipe: true, isConduit: false, route, target);
    Assert(plan.Required && plan.Supported && plan.Kind == SizeTransitionKind.Reducer);
    Assert(plan.Message.Contains("Reducer required"));
    Assert(plan.Message.Contains("Ø200"));
    Assert(plan.Message.Contains("Ø150"));
    Assert(SizeTransition.Plan(true, false, route, RouteSizeSpec.Round(200)).Required == false);
});
Check("SizeTransition plans conduit reducers for diameter changes", () =>
{
    var plan = SizeTransition.Plan(isPipe: false, isConduit: true, RouteSizeSpec.Round(53), RouteSizeSpec.Round(35));
    Assert(plan.Required && plan.Supported && plan.Kind == SizeTransitionKind.Reducer);
    Assert(plan.Message.Contains("Conduit reducer required"));
    Assert(SizeTransition.Describe(RouteSizeSpec.Round(53)) == "Ø53");
});
Check("SizeTransition plans duct transitions for round and rectangular size changes", () =>
{
    var round = SizeTransition.Plan(false, false, RouteSizeSpec.Round(400), RouteSizeSpec.Round(250));
    Assert(round.Required && round.Supported && round.Kind == SizeTransitionKind.DuctTransition);
    Assert(round.Message.Contains("Duct transition required"));
    var rect = SizeTransition.Plan(false, false, RouteSizeSpec.Rectangular(400, 200), RouteSizeSpec.Rectangular(300, 200));
    Assert(rect.Required && rect.Supported && rect.Kind == SizeTransitionKind.DuctTransition);
    Assert(SizeTransition.Describe(RouteSizeSpec.Rectangular(400, 200)) == "400x200");
    var sameRect = SizeTransition.Plan(false, false, RouteSizeSpec.Rectangular(400, 200), RouteSizeSpec.Rectangular(400, 200));
    Assert(!sameRect.Required);
});
Check("SizeTransition flags round-to-rect duct profile changes as transitions", () =>
{
    var plan = SizeTransition.Plan(false, false, RouteSizeSpec.Round(250), RouteSizeSpec.Rectangular(400, 200));
    Assert(plan.Required && plan.Supported && plan.Kind == SizeTransitionKind.DuctTransition);
    Assert(plan.Message.Contains("Profile-changing transitions"));
});
Check("SizeTransition rejects invalid sizes and non-round pipe profiles", () =>
{
    Reject(() => SizeTransition.Plan(true, false, RouteSizeSpec.Round(0), RouteSizeSpec.Round(100)));
    var bad = SizeTransition.Plan(true, false, RouteSizeSpec.Rectangular(100, 100), RouteSizeSpec.Round(100));
    Assert(!bad.Supported && !bad.Required);
});
Check("SlopeGeometry applies percent slope to horizontal runs and preserves vertical runs", () =>
{
    var anchor = new RoutePoint(0, 0, 1000);
    var candidate = new RoutePoint(5000, 0, 1000);
    var sloped = SlopeGeometry.ApplySlope(anchor, candidate, 2.0);
    Assert(Math.Abs(sloped.Z - 1100) < 0.001);
    Assert(Math.Abs(sloped.X - 5000) < 0.001);
    var down = SlopeGeometry.ApplySlope(anchor, new RoutePoint(3000, 4000, 9999), -1.0); // 5m horizontal
    Assert(Math.Abs(down.Z - 950) < 0.001);
    var vertical = SlopeGeometry.ApplySlope(anchor, new RoutePoint(0, 0, 2500), 5.0);
    Assert(Math.Abs(vertical.Z - 2500) < 0.001); // no horizontal run => keep Z
});
Check("SlopeGeometry solves and formats slope percent", () =>
{
    Assert(Math.Abs(SlopeGeometry.SlopePercent(new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 10)) - 1.0) < 0.001);
    Assert(Math.Abs(SlopeGeometry.SlopePercent(new RoutePoint(0, 0, 0), new RoutePoint(0, 0, 10))) < 0.001);
    Assert(SlopeGeometry.Describe(2.5) == "+2.5%");
    Assert(SlopeGeometry.Describe(-1) == "-1%");
    Assert(Math.Abs(SlopeGeometry.SnapPercent(2.49, 0.5) - 2.5) < 0.001);
    Reject(() => SlopeGeometry.NormalizePercent(double.NaN));
});
Check("ElevationSnap snaps to nearest target within tolerance", () =>
{
    var targets = new[]
    {
        new ElevationTarget("Level 1", 0),
        new ElevationTarget("Level 2", 3000),
        new ElevationTarget("MEP Offset", 2700),
    };
    var snapped = ElevationSnap.Apply(new RoutePoint(100, 200, 2985), targets, 30, out var target);
    Assert(target?.Label == "Level 2");
    Assert(Math.Abs(snapped.Z - 3000) < 0.001);
    Assert(Math.Abs(snapped.X - 100) < 0.001);
    var none = ElevationSnap.Apply(new RoutePoint(100, 200, 2500), targets, 30, out var noTarget);
    Assert(noTarget is null && Math.Abs(none.Z - 2500) < 0.001);
});
Check("ElevationSnap ignores invalid targets and handles edge cases", () =>
{
    var targets = new[]
    {
        new ElevationTarget("", 100),
        new ElevationTarget("Bad", double.NaN),
        new ElevationTarget("OK", 100),
    };
    Assert(ElevationSnap.TrySnap(99.9, targets, 1, out var z, out var t));
    Assert(t?.Label == "OK" && Math.Abs(z - 100) < 0.001);
    Assert(!ElevationSnap.TrySnap(double.NaN, targets, 1, out _, out _));
    Assert(!ElevationSnap.TrySnap(100, targets, -1, out _, out _));
});

Check("RouteFeasibility warns on straight reducer transitions and blocks turn+reducer end joins", () =>
{
    var straight = new RouteFeasibilityContext(
        CategoryName: "pipe", IsPipe: true, IsConduit: false, IsRectangularDuct: false,
        DiameterMm: 100, WidthMm: 0, HeightMm: 0, MinimumCurveMm: 3,
        StartKind: RouteStartKind.Standalone, EndKind: RouteEndKind.OpenEnd,
        EndOutward: new RoutePoint(-1, 0, 0), EndHasUnionRule: true, EndHasElbowRule: true,
        EndSizeTransitionMessage: "Reducer required: Ø100 mm -> Ø150 mm.");
    var straightResult = RouteFeasibility.Evaluate(new[] { new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 0) }, straight);
    Assert(straightResult.Severity == RoutePreviewSeverity.SoftWarning);
    Assert(straightResult.Message.Contains("Reducer required"));

    var turn = new RouteFeasibilityContext(
        CategoryName: "pipe", IsPipe: true, IsConduit: false, IsRectangularDuct: false,
        DiameterMm: 100, WidthMm: 0, HeightMm: 0, MinimumCurveMm: 3,
        StartKind: RouteStartKind.Standalone, EndKind: RouteEndKind.OpenEnd,
        EndOutward: new RoutePoint(0, -1, 0), EndHasUnionRule: true, EndHasElbowRule: true,
        EndSizeTransitionMessage: "Reducer required: Ø100 mm -> Ø150 mm.");
    var turnResult = RouteFeasibility.Evaluate(new[] { new RoutePoint(0, 0, 0), new RoutePoint(1000, 0, 0) }, turn);
    Assert(turnResult.Severity == RoutePreviewSeverity.HardBlock);
    Assert(turnResult.Message.Contains("straight approach"));
});
Check("table model creates, edits and clones independent cells", () =>
{
    var table = TableModel.Create(2, 3);
    Assert(table.RowCount == 2 && table.ColumnCount == 3 && table.CellCount == 6);
    table.SetText(1, 2, "Hello");
    table.SetAlignment(1, 2, TableHorizontalAlignment.Justify, TableVerticalAlignment.Bottom);
    Assert(table.Cell(1, 2).Text == "Hello" && table.Cell(1, 2).HorizontalAlignment == TableHorizontalAlignment.Justify);
    var clone = table.Clone(); clone.SetText(1, 2, "Changed");
    Assert(table.Cell(1, 2).Text == "Hello" && clone.Cell(1, 2).Text == "Changed");
    table.Validate(); clone.Validate();
});
Check("table text styles are independent, validated, and cloned", () =>
{
    var table = TableModel.Create(1, 2);
    var style = new TableTextStyle { FontFamily = "Arial", Color = 0x123456, Bold = true, Italic = true };
    table.SetStyle(0, 0, style);
    style.FontFamily = "Changed after assignment";
    Assert(table.Cell(0, 0).Style?.FontFamily == "Arial");
    Assert(table.Cell(0, 1).Style is null);
    Assert(table.Cell(0, 0).GetEffectiveStyle().ToRevitColorParameterValue() == 0x563412);
    var clone = table.Clone();
    clone.Cell(0, 0).Style!.Color = 0xffffff;
    Assert(table.Cell(0, 0).Style.Color == 0x123456);
    RejectTable(() => table.SetStyle(0, 1, new TableTextStyle { FontFamily = "" }));
    RejectTable(() => table.SetStyle(0, 1, new TableTextStyle { Color = 0x1000000 }));
});
Check("table font sizes are validated, cloned, copied, and round-tripped with an older-payload default", () =>
{
    Assert(new TableTextStyle().FontSize == TableTextStyle.DefaultFontSize);
    Assert(TableTextStyle.MinFontSize < TableTextStyle.DefaultFontSize && TableTextStyle.DefaultFontSize < TableTextStyle.MaxFontSize);
    var table = TableModel.Create(1, 3);
    table.SetStyle(0, 0, new TableTextStyle { FontSize = 20.5, Color = 0x123456 });
    Assert(table.Cell(0, 0).Style!.FontSize == 20.5);
    Assert(table.Cell(0, 1).GetEffectiveStyle().FontSize == TableTextStyle.DefaultFontSize);
    Assert(new TableTextStyle { FontSize = 20.5 }.CacheKey != new TableTextStyle { FontSize = 14 }.CacheKey);
    Assert(new TableTextStyle { FontSize = 20.5 }.CacheKey == new TableTextStyle { FontSize = 20.5 }.CacheKey);
    var clone = table.Clone();
    clone.Cell(0, 0).Style!.FontSize = 9;
    Assert(table.Cell(0, 0).Style!.FontSize == 20.5);
    table.CopyCellToRow(0, 0);
    Assert(table.Cell(0, 1).Style!.FontSize == 20.5 && table.Cell(0, 2).Style!.FontSize == 20.5);
    var pasteTable = TableModel.Create(1, 1);
    Assert(pasteTable.PasteCells(new List<List<TableCell>>
        { new() { new TableCell("p") { Style = new TableTextStyle { FontSize = 9 } } } }, 0, 0, 1, 1) == 1);
    Assert(pasteTable.Cell(0, 0).Style!.FontSize == 9);
    RejectTable(() => table.SetStyle(0, 1, new TableTextStyle { FontSize = 0 }));
    RejectTable(() => table.SetStyle(0, 1, new TableTextStyle { FontSize = TableTextStyle.MinFontSize - 0.5 }));
    RejectTable(() => table.SetStyle(0, 1, new TableTextStyle { FontSize = TableTextStyle.MaxFontSize + 1 }));
    RejectTable(() => table.SetStyle(0, 1, new TableTextStyle { FontSize = double.NaN }));
    RejectTable(() => table.SetStyle(0, 1, new TableTextStyle { FontSize = double.PositiveInfinity }));
    RejectTable(() => table.SetStyle(0, 1, new TableTextStyle { IsLegacyDefault = true, FontSize = 18 }));
    var restored = TableSerialization.Restore(TableSerialization.Snapshot(table));
    Assert(restored.Cell(0, 0).Style!.FontSize == 20.5);
    var record = new TableRecord
    {
        Id = "size-table", Kind = "Model", ViewId = "123", ViewUniqueId = "view-unique",
        Table = TableSerialization.Snapshot(table), Origin = new TablePointData(),
        BoundsMin = new TablePointData(), BoundsMax = new TablePointData(),
        RightDirection = new TablePointData { X = 1 }, UpDirection = new TablePointData { Y = 1 }, ViewScale = 100
    };
    var node = System.Text.Json.Nodes.JsonNode.Parse(TableSerialization.Serialize(record))!.AsObject();
    var rows = node["Table"]!.AsObject()["Rows"]!.AsArray();
    foreach (var row in rows)
        foreach (var cell in row.AsArray())
            Assert(cell.AsObject()["Style"]!.AsObject()["FontSize"]!.GetValue<double>() == 20.5);
    foreach (var row in rows)
        foreach (var cell in row.AsArray())
            cell.AsObject()["Style"]!.AsObject().Remove("FontSize");
    var stripped = TableSerialization.Restore(TableSerialization.Deserialize(node.ToJsonString()).Table);
    Assert(stripped.Cell(0, 0).Style!.FontSize == TableTextStyle.DefaultFontSize);
});
Check("table cells copy across a row or column with independent formatting", () =>
{
    var table = TableModel.Create(3, 3);
    table.SetText(1, 1, "source");
    table.SetAlignment(1, 1, TableHorizontalAlignment.Justify, TableVerticalAlignment.Bottom);
    table.SetStyle(1, 1, new TableTextStyle { FontFamily = "Arial", Color = 0x123456, Bold = true, Italic = true });
    table.CopyCellToRow(1, 1);
    for (var column = 0; column < table.ColumnCount; column++)
    {
        Assert(table.Cell(1, column).Text == "source");
        Assert(table.Cell(1, column).HorizontalAlignment == TableHorizontalAlignment.Justify);
        Assert(table.Cell(1, column).VerticalAlignment == TableVerticalAlignment.Bottom);
        Assert(table.Cell(1, column).Style?.Color == 0x123456 && table.Cell(1, column).Style.Bold);
    }
    table.Cell(1, 0).Style!.Color = 0xffffff;
    Assert(table.Cell(1, 1).Style.Color == 0x123456 && table.Cell(1, 2).Style.Color == 0x123456);
    Assert(table.Cell(0, 0).Text == "" && table.Cell(2, 2).Text == "");

    table.CopyCellToColumn(1, 1);
    for (var row = 0; row < table.RowCount; row++)
    {
        Assert(table.Cell(row, 1).Text == "source");
        Assert(table.Cell(row, 1).Style?.FontFamily == "Arial");
    }
    Assert(table.Cell(0, 0).Text == "" && table.Cell(2, 2).Text == "");
});
Check("table fill handle copies a cell across a dragged rectangle with independent formatting", () =>
{
    var table = TableModel.Create(3, 3);
    table.SetText(0, 0, "fill me");
    table.SetAlignment(0, 0, TableHorizontalAlignment.Right, TableVerticalAlignment.Top);
    table.SetStyle(0, 0, new TableTextStyle { FontFamily = "Consolas", Color = 0x00aa00, Bold = true });
    var changed = table.FillCells(0, 0, 1, 1, 0, 0, 3, 3);
    Assert(changed == 8);
    for (var row = 0; row < 3; row++)
        for (var column = 0; column < 3; column++)
        {
            Assert(table.Cell(row, column).Text == "fill me");
            Assert(table.Cell(row, column).HorizontalAlignment == TableHorizontalAlignment.Right);
            Assert(table.Cell(row, column).VerticalAlignment == TableVerticalAlignment.Top);
            Assert(table.Cell(row, column).Style?.FontFamily == "Consolas" && table.Cell(row, column).Style.Bold);
        }
    table.Cell(2, 2).Style!.Color = 0xffffff;
    Assert(table.Cell(0, 0).Style!.Color == 0x00aa00 && table.Cell(0, 1).Style!.Color == 0x00aa00);
    // Filling only inside the source changes nothing.
    Assert(table.FillCells(0, 0, 1, 1, 0, 0, 1, 1) == 0);
});
Check("table fill tiles multi-cell sources backwards and forwards without overwriting the source", () =>
{
    var table = TableModel.Create(2, 4);
    table.SetText(0, 1, "A"); table.SetText(0, 2, "B");
    table.SetStyle(0, 2, new TableTextStyle { Color = 0xff0000 });
    var changed = table.FillCells(0, 1, 1, 2, 0, 0, 1, 4);
    Assert(changed == 2);
    Assert(table.Cell(0, 0).Text == "B" && table.Cell(0, 1).Text == "A" &&
        table.Cell(0, 2).Text == "B" && table.Cell(0, 3).Text == "A");
    Assert(table.Cell(0, 0).Style?.Color == 0xff0000 && table.Cell(0, 2).Style?.Color == 0xff0000);
    Assert(table.Cell(0, 1).Style is null && table.Cell(0, 3).Style is null);
    Assert(table.Cell(1, 0).Text == "" && table.Cell(1, 3).Text == "");
    // Downward fill of a two-row source pattern.
    table.SetText(1, 1, "C");
    Assert(table.FillCells(0, 1, 2, 1, 0, 1, 2, 3) == 4);
    Assert(table.Cell(0, 3).Text == "A" && table.Cell(1, 3).Text == "C");
});
Check("table paste tiles a cloned pattern and rejects invalid blocks", () =>
{
    var table = TableModel.Create(3, 3);
    var pattern = new List<List<TableCell>>
    {
        new() { new TableCell("x"), new TableCell("y") },
        new() { new TableCell("z"), new TableCell("w") }
    };
    pattern[0][1].Style = new TableTextStyle { Color = 0x0000ff, Italic = true };
    Assert(table.PasteCells(pattern, 0, 0, 3, 3) == 9);
    Assert(table.Cell(0, 0).Text == "x" && table.Cell(0, 1).Text == "y" &&
        table.Cell(1, 0).Text == "z" && table.Cell(2, 2).Text == "x");
    Assert(table.Cell(0, 1).Style?.Italic == true && table.Cell(2, 1).Style?.Color == 0x0000ff);
    pattern[0][0].Text = "changed after paste";
    table.Cell(2, 1).Style!.Color = 0xffffff;
    Assert(table.Cell(0, 0).Text == "x" && table.Cell(0, 1).Style!.Color == 0x0000ff);
    RejectTable(() => table.PasteCells(pattern, 2, 2, 2, 1));
    RejectTable(() => table.PasteCells(new List<List<TableCell>>(), 0, 0, 1, 1));
    RejectTable(() => table.PasteCells(new List<List<TableCell>> { new() { new TableCell("a"), new TableCell("b") }, new() { new TableCell("c") } }, 0, 0, 1, 1));
    RejectTable(() => table.FillCells(0, 0, 0, 1, 0, 0, 1, 1));
    RejectTable(() => table.FillCells(2, 2, 2, 1, 0, 0, 1, 1));
    RejectTable(() => table.FillCells(0, 0, 1, 1, 0, 2, 1, 2));
});
Check("table rows and columns can be inserted and removed without losing peers", () =>
{
    var table = TableModel.Create(2, 2);
    table.SetText(0, 0, "keep"); table.SetText(1, 1, "also keep");
    table.AddRow(1); table.AddColumn(1);
    Assert(table.RowCount == 3 && table.ColumnCount == 3);
    Assert(table.Cell(0, 0).Text == "keep" && table.Cell(2, 2).Text == "also keep");
    Assert(table.Cell(1, 1).Text == "");
    table.RemoveRow(1); table.RemoveColumn(1);
    Assert(table.RowCount == 2 && table.ColumnCount == 2 && table.Cell(1, 1).Text == "also keep");
    table.RemoveRow(0);
    Assert(table.RowCount == 1);
    RejectTable(() => table.RemoveRow(0));
});
Check("table rows and columns can be reordered with their sizes and cell data", () =>
{
    var table = TableModel.Create(3, 3);
    table.ResizeRow(0, 70); table.ResizeColumn(0, 190);
    table.SetText(0, 0, "first row and column");
    table.SetText(2, 2, "last");
    table.MoveRow(0, 2);
    Assert(table.Cell(2, 0).Text == "first row and column" && table.RowHeights[2] == 70);
    table.MoveColumn(0, 2);
    Assert(table.Cell(2, 2).Text == "first row and column" && table.ColumnWidths[2] == 190);
    Assert(table.Cell(1, 1).Text == "last");
    RejectTable(() => table.MoveRow(-1, 0));
    RejectTable(() => table.MoveColumn(0, 3));
});
Check("table dimensions, text and sizes are bounded", () =>
{
    Reject(() => TableModel.Create(0, 2));
    Reject(() => TableModel.Create(2, TableModel.MaxColumns + 1));
    TableModel.Create(TableModel.MaxRows, TableModel.MaxColumns).Validate();
    var table = TableModel.Create(1, 1);
    table.ResizeColumn(0, -100); Assert(table.ColumnWidths[0] == TableModel.MinColumnWidth);
    table.ResizeColumn(0, 100000); Assert(table.ColumnWidths[0] == TableModel.MaxColumnWidth);
    Reject(() => table.ResizeRow(0, double.NaN));
    RejectTable(() => table.ScaleFactor = double.NaN);
    RejectTable(() => table.ScaleFactor = TableModel.MaxScaleFactor + 1);
    Reject(() => table.SetText(0, 0, new string('x', TableModel.MaxCellTextLength + 1)));
});
Check("table equalize spacing averages a range while preserving the total", () =>
{
    var table = TableModel.Create(3, 4);
    table.ResizeRow(0, 30); table.ResizeRow(1, 60); table.ResizeRow(2, 90);
    table.ResizeColumn(0, 100); table.ResizeColumn(1, 200); table.ResizeColumn(2, 300); table.ResizeColumn(3, 400);
    var rowTotal = table.RowHeights.Sum();
    var columnTotal = table.ColumnWidths.Sum();
    Assert(Math.Abs(table.EqualizeAllRowHeights() - 60) < 1e-9);
    Assert(table.RowHeights.All(height => Math.Abs(height - 60) < 1e-9));
    Assert(Math.Abs(table.RowHeights.Sum() - rowTotal) < 1e-9);
    Assert(Math.Abs(table.EqualizeAllColumnWidths() - 250) < 1e-9);
    Assert(table.ColumnWidths.All(width => Math.Abs(width - 250) < 1e-9));
    Assert(Math.Abs(table.ColumnWidths.Sum() - columnTotal) < 1e-9);
    // A subset range equalizes only those rows/columns.
    table.ResizeRow(0, 20); table.ResizeRow(1, 40); table.ResizeRow(2, 100);
    Assert(Math.Abs(table.EqualizeRowHeights(0, 1) - 30) < 1e-9);
    Assert(Math.Abs(table.RowHeights[0] - 30) < 1e-9 && Math.Abs(table.RowHeights[1] - 30) < 1e-9);
    Assert(Math.Abs(table.RowHeights[2] - 100) < 1e-9);
    table.ResizeColumn(1, 100); table.ResizeColumn(2, 200); table.ResizeColumn(3, 300);
    Assert(Math.Abs(table.EqualizeColumnWidths(1, 3) - 200) < 1e-9);
    Assert(Math.Abs(table.ColumnWidths[0] - 250) < 1e-9);
    Assert(table.ColumnWidths.Skip(1).All(width => Math.Abs(width - 200) < 1e-9));
    // A single row/column is a no-op returning its current size.
    Assert(table.EqualizeRowHeights(2, 2) == 100);
    Assert(table.EqualizeColumnWidths(0, 0) == 250);
    // Already-equal sizes stay equal.
    Assert(Math.Abs(table.EqualizeRowHeights(0, 1) - 30) < 1e-9);
    table.Validate();
    RejectTable(() => table.EqualizeRowHeights(-1, 1));
    RejectTable(() => table.EqualizeRowHeights(0, 3));
    RejectTable(() => table.EqualizeRowHeights(2, 1));
    RejectTable(() => table.EqualizeColumnWidths(0, 4));
    RejectTable(() => table.EqualizeColumnWidths(3, 2));
});
Check("table fit to content sets measured sizes with clamping and validation", () =>
{
    var table = TableModel.Create(3, 3);
    table.FitColumnWidths(0, 2, new[] { 120d, 240d, 360d });
    Assert(table.ColumnWidths[0] == 120 && table.ColumnWidths[1] == 240 && table.ColumnWidths[2] == 360);
    table.FitRowHeights(0, 2, new[] { 40d, 80d, 120d });
    Assert(table.RowHeights[0] == 40 && table.RowHeights[1] == 80 && table.RowHeights[2] == 120);
    // A subset range fits only those rows/columns.
    table.FitColumnWidths(1, 2, new[] { 100d, 200d });
    Assert(table.ColumnWidths[0] == 120 && table.ColumnWidths[1] == 100 && table.ColumnWidths[2] == 200);
    table.FitRowHeights(0, 1, new[] { 50d, 60d });
    Assert(table.RowHeights[0] == 50 && table.RowHeights[1] == 60 && table.RowHeights[2] == 120);
    // A single row/column fits (unlike equalize, which is a no-op for one).
    table.FitColumnWidths(0, 0, new[] { 180d });
    Assert(table.ColumnWidths[0] == 180);
    table.FitRowHeights(2, 2, new[] { 90d });
    Assert(table.RowHeights[2] == 90);
    // Out-of-range measurements clamp to the allowed sizes.
    table.FitColumnWidths(0, 0, new[] { 1d });
    Assert(table.ColumnWidths[0] == TableModel.MinColumnWidth);
    table.FitColumnWidths(0, 0, new[] { 100000d });
    Assert(table.ColumnWidths[0] == TableModel.MaxColumnWidth);
    table.FitRowHeights(0, 0, new[] { 1d });
    Assert(table.RowHeights[0] == TableModel.MinRowHeight);
    table.Validate();
    RejectTable(() => table.FitColumnWidths(0, 2, new[] { 100d, 200d }));
    RejectTable(() => table.FitColumnWidths(0, 3, new[] { 100d, 200d, 300d, 400d }));
    RejectTable(() => table.FitColumnWidths(2, 1, new[] { 100d }));
    RejectTable(() => table.FitColumnWidths(0, 0, new[] { double.NaN }));
    RejectTable(() => table.FitRowHeights(0, 0, new[] { double.PositiveInfinity }));
    RejectTable(() => table.FitRowHeights(0, 2, new[] { 50d }));
});
Check("table layout calculates cumulative cell rectangles", () =>
{
    var rectangles = TableLayout.CellRectangles(new[] { 10d, 20d }, new[] { 5d, 7d });
    Assert(rectangles.Count == 4);
    Assert(rectangles[0] == new TableRectangle(0, 0, 10, 5));
    Assert(rectangles[1] == new TableRectangle(10, 0, 20, 5));
    Assert(rectangles[2] == new TableRectangle(0, 5, 10, 7));
    Assert(rectangles[3].Right == 30 && rectangles[3].Bottom == 12);
});
Check("table grid is emitted as explicit cell-edge segments", () =>
{
    var segments = TableLayout.GridSegments(new[] { 10d, 20d }, new[] { 5d, 7d });
    Assert(segments.Count == 12);
    Assert(segments[0] == new TableGridSegment(0, 0, 0, 5));
    Assert(segments[1] == new TableGridSegment(0, 5, 0, 12));
    Assert(segments[4] == new TableGridSegment(30, 0, 30, 5));
    Assert(segments[6] == new TableGridSegment(0, 0, 10, 0));
    Assert(segments[10] == new TableGridSegment(0, 12, 10, 12));
    Assert(segments.All(segment => segment.X1 != segment.X2 || segment.Y1 != segment.Y2));
    Assert(TableLayout.GridSegments(new[] { 10d, 10d, 10d }, new[] { 5d, 5d, 5d }).Count == 24);
    RejectTable(() => TableLayout.GridSegments(new[] { 10d, 0d }, new[] { 5d }));
});
Check("table annotation placement scales paper offsets by the view scale", () =>
{
    // Regression: in a scaled view the grid and TextNote.Coord positions are
    // model coordinates, while layout and TextNote sizes are paper feet.
    // Placing paper offsets unscaled collapsed the grid to 1:1 model size
    // and piled every cell's (correctly scaled) text around the origin.
    Assert(TableLayout.PaperToModelScale(100, isSheetView: false) == 100);
    Assert(TableLayout.PaperToModelScale(48, isSheetView: false) == 48);
    Assert(TableLayout.PaperToModelScale(1, isSheetView: false) == 1);
    Assert(TableLayout.PaperToModelScale(0, isSheetView: false) == 1);
    Assert(TableLayout.PaperToModelScale(100, isSheetView: true) == 1);
    // Default 3x3 table: 160-unit columns and 56-unit rows at 96 dpi.
    var paperFeetPerUnit = 25.4 / 96 / 304.8;
    var columnWidths = new[] { 160d, 160d, 160d }.Select(width => width * paperFeetPerUnit).ToArray();
    var rowHeights = new[] { 56d, 56d, 56d }.Select(height => height * paperFeetPerUnit).ToArray();
    var segments = TableLayout.GridSegments(columnWidths, rowHeights);
    var planScale = TableLayout.PaperToModelScale(100, isSheetView: false);
    var modelWidth = segments.Max(segment => Math.Max(
        TableLayout.PaperToModelFeet(segment.X1, planScale), TableLayout.PaperToModelFeet(segment.X2, planScale)));
    var modelHeight = segments.Max(segment => Math.Max(
        TableLayout.PaperToModelFeet(segment.Y1, planScale), TableLayout.PaperToModelFeet(segment.Y2, planScale)));
    Assert(Math.Abs(modelWidth - 480 * paperFeetPerUnit * 100) < 1e-9);
    Assert(Math.Abs(modelHeight - 168 * paperFeetPerUnit * 100) < 1e-9);
    Assert(modelWidth > 40 && modelHeight > 10);
    var sheetScale = TableLayout.PaperToModelScale(100, isSheetView: true);
    Assert(Math.Abs(TableLayout.PaperToModelFeet(480 * paperFeetPerUnit, sheetScale) - 480 * paperFeetPerUnit) < 1e-12);
    RejectTable(() => TableLayout.PaperToModelFeet(1, 0));
    RejectTable(() => TableLayout.PaperToModelFeet(double.NaN, 100));
});
Check("table wrapping keeps words together and retains long words", () =>
{
    var lines = TableLayout.WrapWordIndices(new[] { 4d, 4d, 4d }, 9, 1);
    Assert(lines.Count == 2 && lines[0].SequenceEqual(new[] { 0, 1 }) && lines[1].SequenceEqual(new[] { 2 }));
    var longWord = TableLayout.WrapWordIndices(new[] { 20d, 2d }, 10, 1);
    Assert(longWord.Count == 2 && longWord[0].SequenceEqual(new[] { 0 }) && longWord[1].SequenceEqual(new[] { 1 }));
    Assert(TableLayout.WrapWordIndices(Array.Empty<double>(), 10, 1).Count == 1);
});
Check("table justification distributes words to both usable edges", () =>
{
    var offsets = TableLayout.JustifiedOffsets(new[] { 2d, 3d, 1d }, 12, 1);
    Assert(offsets.SequenceEqual(new[] { 0d, 5d, 11d }));
    Assert(Math.Abs(offsets[^1] + 1 - 12) < 1e-9);
    Assert(TableLayout.JustifiedOffsets(new[] { 4d }, 12, 1).SequenceEqual(new[] { 0d }));
    var natural = TableLayout.JustifiedOffsets(new[] { 2d, 3d }, 4, 1);
    Assert(natural.SequenceEqual(new[] { 0d, 3d }));
    Assert(TableLayout.JustifiedOffsets(new[] { 2d, 3d }, 12, 1, justify: false).SequenceEqual(new[] { 0d, 3d }));
});
Check("table vertical alignment positions the whole text block", () =>
{
    Assert(TableLayout.VerticalBlockTop(10, 100, 5, 20, TableVerticalAlignment.Top) == 15);
    Assert(TableLayout.VerticalBlockTop(10, 100, 5, 20, TableVerticalAlignment.Center) == 50);
    Assert(TableLayout.VerticalBlockTop(10, 100, 5, 20, TableVerticalAlignment.Bottom) == 85);
    Assert(TableLayout.SplitParagraphs("a\r\nb\vc").SequenceEqual(new[] { "a", "b", "c" }));
    Assert(TableLayout.TextNoteLineBreaks("a\r\nb\rc\vd\ne") == "a\vb\vc\vd\ve");
    Assert(!TableLayout.TextNoteLineBreaks("a\nb").Contains('\n'));
    Assert(TableLayout.Words(" one  two\tthree ").SequenceEqual(new[] { "one", "two", "three" }));
});
Check("table color presets are unique valid swatches with expected anchors", () =>
{
    var presets = TableColorPresets.All;
    Assert(presets.Count == 16);
    Assert(presets.Select(preset => preset.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == presets.Count);
    Assert(presets.Select(preset => preset.Rgb).Distinct().Count() == presets.Count);
    Assert(presets.All(preset => !string.IsNullOrWhiteSpace(preset.Name) && preset.Rgb >= 0 && preset.Rgb <= 0xffffff));
    Assert(TableColorPresets.Find(0x000000)?.Name == "Black");
    Assert(TableColorPresets.Find(0xffffff)?.Name == "White");
    Assert(TableColorPresets.Find(0xff0000)?.Name == "Red");
    Assert(TableColorPresets.Find(0x123456) is null);
    var red = TableColorPresets.Find(0xff0000)!.Value;
    Assert(red.Red == 255 && red.Green == 0 && red.Blue == 0 && red.Hex == "#FF0000");
    var orange = TableColorPresets.Find(0xffa500)!.Value;
    Assert(orange.Red == 255 && orange.Green == 165 && orange.Blue == 0);
});
Check("table persistence round-trips text, alignment, sizes and placement", () =>
{
    var table = TableModel.Create(2, 2);
    table.ScaleFactor = 1.5;
    table.FixedRowHeights = true;
    table.ResizeColumn(0, 173.5); table.ResizeRow(1, 92.25);
    table.SetText(0, 0, "Revision ✅\nsecond line");
    table.SetAlignment(0, 0, TableHorizontalAlignment.Justify, TableVerticalAlignment.Bottom);
    table.SetStyle(0, 0, new TableTextStyle { FontFamily = "Arial", Color = 0x123456, Bold = true, Italic = true });
    table.SetText(1, 1, " arbitrary text ");
    var record = new TableRecord
    {
        Id = "table-test", Kind = "Model", ViewId = "123", ViewUniqueId = "view-unique",
        AnchorUniqueId = "anchor-unique",
        Table = TableSerialization.Snapshot(table),
        Origin = new TablePointData { X = 10, Y = 20, Z = 30 },
        BoundsMin = new TablePointData { X = 9, Y = 19, Z = 29 },
        BoundsMax = new TablePointData { X = 50, Y = 60, Z = 70 },
        RightDirection = new TablePointData { X = 1 }, UpDirection = new TablePointData { Y = 1 },
        ViewScale = 100
    };
    var restoredRecord = TableSerialization.Deserialize(TableSerialization.Serialize(record));
    var restored = TableSerialization.Restore(restoredRecord.Table);
    Assert(restored.RowCount == 2 && restored.ColumnCount == 2);
    Assert(restored.ColumnWidths[0] == 173.5 && restored.RowHeights[1] == 92.25 && restored.ScaleFactor == 1.5 && restored.FixedRowHeights);
    Assert(restored.Cell(0, 0).Text == "Revision ✅\nsecond line");
    Assert(restored.Cell(0, 0).HorizontalAlignment == TableHorizontalAlignment.Justify);
    Assert(restored.Cell(0, 0).VerticalAlignment == TableVerticalAlignment.Bottom);
    Assert(restored.Cell(0, 0).Style?.FontFamily == "Arial" && restored.Cell(0, 0).Style!.Color == 0x123456);
    Assert(restored.Cell(0, 0).Style!.Bold && restored.Cell(0, 0).Style.Italic);
    Assert(!restored.Cell(0, 0).Style.IsLegacyDefault);
    Assert(restored.Cell(1, 1).Style is null);
    Assert(restored.Cell(1, 1).Text == " arbitrary text ");
    Assert(restoredRecord.ViewScale == 100 && restoredRecord.Origin.Z == 30);
    Assert(restoredRecord.ViewUniqueId == "view-unique" && restoredRecord.AnchorUniqueId == "anchor-unique");
});
Check("table persistence migrates legacy styles explicitly and preserves current omissions", () =>
{
    var table = TableModel.Create(1, 1);
    var record = new TableRecord
    {
        Id = "legacy-table", Kind = "Model", ViewId = "123", ViewUniqueId = "view-unique",
        Table = TableSerialization.Snapshot(table), Origin = new TablePointData(),
        BoundsMin = new TablePointData(), BoundsMax = new TablePointData(),
        RightDirection = new TablePointData { X = 1 }, UpDirection = new TablePointData { Y = 1 }, ViewScale = 100
    };
    var currentJson = TableSerialization.Serialize(record);
    var legacyNode = System.Text.Json.Nodes.JsonNode.Parse(currentJson)!.AsObject();
    legacyNode["Version"] = System.Text.Json.Nodes.JsonValue.Create(TableRecord.LegacyVersion);
    var legacyTable = legacyNode["Table"]!.AsObject();
    legacyTable.Remove("ScaleFactor"); // pre-scale payloads default to 100%
    legacyTable.Remove("FixedRowHeights"); // old tables retain automatic row fitting
    var legacyRows = legacyTable["Rows"]!.AsArray();
    foreach (var row in legacyRows)
        foreach (var cell in row.AsArray()) cell.AsObject().Remove("Style");
    var legacy = TableSerialization.Deserialize(legacyNode.ToJsonString());
    Assert(legacy.Version == TableRecord.CurrentVersion);
    var legacyModel = TableSerialization.Restore(legacy.Table);
    Assert(legacyModel.ScaleFactor == 1.0 && !legacyModel.FixedRowHeights);
    Assert(legacyModel.Cell(0, 0).Style is not null);
    var legacyStyle = legacyModel.Cell(0, 0).Style!;
    Assert(legacyStyle.FontFamily == TableTextStyle.DefaultFontFamily);
    Assert(legacyStyle.Color == TableTextStyle.DefaultColor);
    Assert(!legacyStyle.Bold && !legacyStyle.Italic && legacyStyle.IsLegacyDefault);
    Assert(legacyStyle.FontSize == TableTextStyle.DefaultFontSize);

    var currentNode = System.Text.Json.Nodes.JsonNode.Parse(currentJson)!.AsObject();
    var currentRows = currentNode["Table"]!.AsObject()["Rows"]!.AsArray();
    foreach (var row in currentRows)
        foreach (var cell in row.AsArray()) cell.AsObject().Remove("Style");
    var current = TableSerialization.Deserialize(currentNode.ToJsonString());
    Assert(current.Version == TableRecord.CurrentVersion && current.Table.Rows[0][0].Style is null);
});
Check("table persistence rejects malformed or unsafe saved data", () =>
{
    RejectTable(() => TableSerialization.Deserialize("not json"));
    var table = TableModel.Create(1, 1);
    var record = new TableRecord
    {
        Id = "table-test", Kind = "Model", ViewId = "123", Table = TableSerialization.Snapshot(table),
        Origin = new TablePointData(), BoundsMin = new TablePointData(), BoundsMax = new TablePointData(),
        RightDirection = new TablePointData { X = 1 }, UpDirection = new TablePointData { Y = 1 }, ViewScale = 100
    };
    var validJson = TableSerialization.Serialize(record);
    record.Version = 99; RejectTable(() => TableSerialization.Serialize(record)); record.Version = TableRecord.CurrentVersion;
    record.Table.ColumnWidths[0] = -1; RejectTable(() => TableSerialization.Serialize(record)); record.Table.ColumnWidths[0] = TableModel.DefaultColumnWidth;
    record.Table.Rows[0][0].Horizontal = 99; RejectTable(() => TableSerialization.Serialize(record)); record.Table.Rows[0][0].Horizontal = 0;
    record.Origin.X = double.NaN; RejectTable(() => TableSerialization.Serialize(record)); record.Origin.X = 0;
    Assert(TableSerialization.Deserialize(validJson).Id == "table-test");
    record.Kind = "Annotation"; record.ViewId = ""; record.ViewUniqueId = "view-unique";
    record.AnchorUniqueId = "anchor-unique";
    var uniqueOnly = TableSerialization.Deserialize(TableSerialization.Serialize(record));
    Assert(uniqueOnly.ViewUniqueId == "view-unique" && uniqueOnly.AnchorUniqueId == "anchor-unique");
    record.AnchorUniqueId = ""; RejectTable(() => TableSerialization.Serialize(record));
});
Console.WriteLine($"{passed} geometry tests passed. Revit integration still requires an in-host smoke test.");
