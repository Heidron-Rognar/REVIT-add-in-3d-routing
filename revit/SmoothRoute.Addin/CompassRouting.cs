namespace SmoothRoute;

// These names deliberately refer to internal axes, NOT Project North or True North.
public enum CompassDirection { North, South, East, West, Up, Down }

public static class CompassRouting
{
    public static (int Axis, int Sign) Axis(CompassDirection direction) => direction switch
    {
        CompassDirection.North => (1, 1), CompassDirection.South => (1, -1),
        CompassDirection.East => (0, 1), CompassDirection.West => (0, -1),
        CompassDirection.Up => (2, 1), CompassDirection.Down => (2, -1),
        _ => throw new ArgumentException("Unknown compass direction.")
    };

    public static string Label(CompassDirection direction) => direction switch
    {
        CompassDirection.North => "N · +Y (internal)", CompassDirection.South => "S · −Y (internal)",
        CompassDirection.East => "E · +X (internal)", CompassDirection.West => "W · −X (internal)",
        CompassDirection.Up => "U · +Z", CompassDirection.Down => "D · −Z",
        _ => throw new ArgumentException("Unknown compass direction.")
    };

    public static RoutingPlane PlaneFor(CompassDirection direction, RoutingPlane current) => direction switch
    {
        CompassDirection.North or CompassDirection.South => RoutingPlane.YZ,
        CompassDirection.East or CompassDirection.West => RoutingPlane.XZ,
        CompassDirection.Up or CompassDirection.Down => current == RoutingPlane.XY ? RoutingPlane.XZ : current,
        _ => throw new ArgumentException("Unknown compass direction.")
    };

    // Every internal axis lies in two orthogonal primary planes (X in XY/XZ, Y in XY/YZ, Z in XZ/YZ).
    public static RoutingPlane AlternatePlaneFor(CompassDirection direction, RoutingPlane current) => direction switch
    {
        CompassDirection.North or CompassDirection.South => current == RoutingPlane.XY ? RoutingPlane.YZ : RoutingPlane.XY,
        CompassDirection.East or CompassDirection.West => current == RoutingPlane.XY ? RoutingPlane.XZ : RoutingPlane.XY,
        CompassDirection.Up or CompassDirection.Down => current == RoutingPlane.YZ ? RoutingPlane.XZ : RoutingPlane.YZ,
        _ => throw new ArgumentException("Unknown compass direction.")
    };

    // Apply AFTER grid snapping, instead of Ortho. Opposite-side motion clamps to the anchor;
    // the normal route validation rejects that zero-length pick rather than routing backwards.
    public static RoutePoint Constrain(RoutePoint candidate, RoutePoint anchor, CompassDirection direction)
    {
        if (new[] { candidate.X, candidate.Y, candidate.Z, anchor.X, anchor.Y, anchor.Z }.Any(n => !double.IsFinite(n)))
            throw new ArgumentException("Compass picks require finite coordinates.");
        var (axis, sign) = Axis(direction);
        var signedLength = (PlaneRouting.Component(candidate, axis) - PlaneRouting.Component(anchor, axis)) * sign;
        var value = PlaneRouting.Component(anchor, axis) + sign * Math.Max(0, signedLength);
        return axis switch { 0 => anchor with { X = value }, 1 => anchor with { Y = value }, _ => anchor with { Z = value } };
    }
}

// Revit/WPF-independent state for the local, one-shot Tab prefix. Time is injected for tests.
public sealed class CompassShortcuts
{
    public const long PrefixTimeoutMs = 1200;
    private long? _armedAt;
    private CompassDirection? _beforeTab;
    public RoutingPlane Plane { get; private set; } = RoutingPlane.XY;
    public CompassDirection? Direction { get; private set; }

    public void Cycle(bool reverse, long nowMs, bool armPrefix = true)
    {
        _beforeTab = Direction;
        Direction = null;
        Plane = PlaneRouting.Cycle(Plane, reverse);
        _armedAt = armPrefix ? nowMs : null;
    }

    public void CancelPrefix() => _armedAt = null;

    public void Select(CompassDirection? direction)
    {
        CancelPrefix();
        Direction = direction;
        if (direction is { } selected) Plane = CompassRouting.PlaneFor(selected, Plane);
    }

    public bool TryConsumePrefix(long nowMs)
    {
        var armed = _armedAt; CancelPrefix();
        return armed is { } at && nowMs >= at && nowMs - at <= PrefixTimeoutMs;
    }

    public bool TryLetter(char letter, long nowMs)
    {
        if (_armedAt is not { } armed || nowMs < armed || nowMs - armed > PrefixTimeoutMs)
        {
            CancelPrefix(); return false;
        }
        CancelPrefix(); // Every subsequent key consumes the prefix, including an unknown letter.
        var selected = char.ToUpperInvariant(letter) switch
        {
            'N' => CompassDirection.North, 'S' => CompassDirection.South,
            'E' => CompassDirection.East, 'W' => CompassDirection.West,
            'U' => CompassDirection.Up, 'D' => CompassDirection.Down,
            _ => (CompassDirection?)null
        };
        if (letter is 'F' or 'f') { Direction = null; return true; }
        if (selected is null) return false;
        Direction = selected == _beforeTab ? null : selected;
        // Even when toggling off, retain the plane that contains the chosen direction.
        Plane = CompassRouting.PlaneFor(selected.Value, Plane);
        return true;
    }

    // When a flat ViewCube face makes the default compass plane edge-on (e.g. East in Top view
    // or Up in Right view), switch to the orthogonal plane that also contains the active axis.
    public bool EnsureVisiblePlane(RoutePoint viewDirection)
    {
        if (Direction is not { } dir) return false;
        if (!ViewportPlanes.IsEdgeOn(ViewportPlanes.FromAxis(Plane), viewDirection)) return false;
        var alt = CompassRouting.AlternatePlaneFor(dir, Plane);
        if (ViewportPlanes.IsEdgeOn(ViewportPlanes.FromAxis(alt), viewDirection)) return false;
        Plane = alt;
        return true;
    }
}
