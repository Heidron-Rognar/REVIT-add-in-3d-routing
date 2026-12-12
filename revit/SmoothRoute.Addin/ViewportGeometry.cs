namespace SmoothRoute;

public readonly record struct ScreenPosition(double X, double Y);
public readonly record struct ScreenBounds(double Left, double Top, double Right, double Bottom)
{
    public bool Contains(ScreenPosition p) => p.X >= Left && p.X <= Right && p.Y >= Top && p.Y <= Bottom;
}
public enum PreviewInk { Route, Candidate, Warning, Invalid, Plane, AxisU, AxisV, Nearby, NearbyBlocked, Dimension, DimensionDraft, DimensionText, DimensionDraftText, Anchor }
public readonly record struct PreviewLine(RoutePoint A, RoutePoint B, PreviewInk Ink);

// Pure geometry in millimetres. No Revit API, document mutation, input hooks or screen assumptions.
public static class ViewportGeometry
{
    public static RoutePoint Add(RoutePoint a, RoutePoint b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static RoutePoint Subtract(RoutePoint a, RoutePoint b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static RoutePoint Scale(RoutePoint p, double scale) => new(p.X * scale, p.Y * scale, p.Z * scale);
    public static double Dot(RoutePoint a, RoutePoint b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static RoutePoint Cross(RoutePoint a, RoutePoint b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public static RoutePoint Unit(RoutePoint p)
    {
        var n = Math.Sqrt(Dot(p, p));
        if (!double.IsFinite(n) || n <= 1e-12) throw new ArgumentException("Invalid view direction.");
        return Scale(p, 1 / n);
    }
    private static bool Finite(RoutePoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
    private static RoutePoint Basis(int axis) => axis switch { 0 => new(1, 0, 0), 1 => new(0, 1, 0), _ => new(0, 0, 1) };

    public static bool TryProject(ScreenPosition cursor, ScreenBounds bounds, RoutePoint lowerLeft, RoutePoint upperRight,
        RoutePoint right, RoutePoint up, RoutePoint viewDirection, RoutePoint anchor, RoutingPlane plane,
        out RoutePoint result, out string reason) =>
        TryProject(cursor, bounds, lowerLeft, upperRight, right, up, viewDirection, anchor,
            ViewportPlanes.FromAxis(plane), out result, out reason);

    public static bool TryProject(ScreenPosition cursor, ScreenBounds bounds, RoutePoint lowerLeft, RoutePoint upperRight,
        RoutePoint right, RoutePoint up, RoutePoint viewDirection, RoutePoint anchor, ViewportPlane plane,
        out RoutePoint result, out string reason)
    {
        result = anchor; reason = "";
        if (!double.IsFinite(cursor.X) || !double.IsFinite(cursor.Y) ||
            !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom) ||
            bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top || !bounds.Contains(cursor) ||
            !Finite(lowerLeft) || !Finite(upperRight) || !Finite(anchor))
        { reason = "Pointer is outside the active drawing area."; return false; }
        try
        {
            right = Unit(right); up = Unit(up); viewDirection = Unit(viewDirection);
            var normal = ViewportPlanes.Frame(plane).Normal;
            var denominator = Dot(viewDirection, normal);
            if (Math.Abs(denominator) < ViewportPlanes.EdgeOnCosine)
            { reason = "The working plane is edge-on to this view. Switch plane (Tab) or hold Space to orbit."; return false; }
            var span = Subtract(upperRight, lowerLeft);
            var x = (cursor.X - bounds.Left) / (bounds.Right - bounds.Left);
            var y = 1 - (cursor.Y - bounds.Top) / (bounds.Bottom - bounds.Top);
            var onView = Add(lowerLeft, Add(Scale(right, Dot(span, right) * x), Scale(up, Dot(span, up) * y)));
            result = Add(onView, Scale(viewDirection, Dot(Subtract(anchor, onView), normal) / denominator));
            if (!Finite(result)) { reason = "Could not project this point onto the working plane."; return false; }
            return true;
        }
        catch (ArgumentException ex) { reason = ex.Message; return false; }
    }

    // Before the first click the working plane is only a guide: on a flat ViewCube face (Top, Front,
    // Right) the plane that is *correct* for that face is drawn straight down the camera's line of
    // sight, so the whole grid collapses onto one line and the view looks empty. That is why the
    // guide must be drawn on whatever plane is actually face-on to the camera — `ViewportPlanes.`
    // `BestFacingPlane` with no current plane — while the route itself keeps its real plane.
    // The anchor is also marked with a bold upright cross, which stays visible in every view,
    // so "I cannot see where my start is" becomes impossible.
    public static IReadOnlyList<PreviewLine> BuildAnchorPreview(RoutePoint seed, RoutePoint? cursor, bool valid, double gridStepMm,
        ViewportPlane plane = ViewportPlane.XY, ViewportPlane? gridPlane = null)
    {
        var lines = BuildPreview(new[] { seed }, null, false, gridPlane ?? plane, 1, gridStepMm).ToList();
        var markerRadius = gridStepMm * 1.2;
        foreach (var axis in new[] { Basis(0), Basis(1), Basis(2) })
        {
            lines.Add(new PreviewLine(Subtract(seed, Scale(axis, markerRadius)),
                Add(seed, Scale(axis, markerRadius)), PreviewInk.Anchor));
        }
        if (cursor is { } p && Finite(p))
        {
            var size = gridStepMm * 0.2;
            var ink = valid ? PreviewInk.Candidate : PreviewInk.Invalid;
            var frame = ViewportPlanes.Frame(gridPlane ?? plane);
            lines.Add(new PreviewLine(Add(p, Scale(frame.U, -size)), Add(p, Scale(frame.U, size)), ink));
            lines.Add(new PreviewLine(Add(p, Scale(frame.V, -size)), Add(p, Scale(frame.V, size)), ink));
        }
        return lines;
    }

    public static IReadOnlyList<PreviewLine> BuildPreview(IReadOnlyList<RoutePoint> points, RoutePoint? candidate,
        bool candidateValid, RoutingPlane plane, double diameterMm, double gridStepMm) =>
        BuildPreview(points, candidate, candidateValid, ViewportPlanes.FromAxis(plane), diameterMm, gridStepMm);

    public static IReadOnlyList<PreviewLine> BuildPreview(IReadOnlyList<RoutePoint> points, RoutePoint? candidate,
        bool candidateValid, ViewportPlane plane, double diameterMm, double gridStepMm,
        PreviewInk? candidateInk = null, IReadOnlySet<int>? warningSegments = null,
        IReadOnlySet<int>? invalidSegments = null, RoutePoint? failedCorner = null, IReadOnlyList<double>? segmentDiameters = null)
    {
        if (points.Count == 0 || points.Count > RouteGeometry.MaxPoints || points.Any(p => !Finite(p)) ||
            !double.IsFinite(diameterMm) || diameterMm <= 0 || !double.IsFinite(gridStepMm) || gridStepMm <= 0)
            throw new ArgumentException("Invalid preview geometry.");
        var lines = new List<PreviewLine>();
        var anchor = points[^1]; var frame = ViewportPlanes.Frame(plane);
        var a = frame.U; var b = frame.V; var extent = gridStepMm * 4;
        for (var i = -4; i <= 4; i++)
        {
            var shiftA = Add(anchor, Scale(a, i * gridStepMm));
            var shiftB = Add(anchor, Scale(b, i * gridStepMm));
            lines.Add(new PreviewLine(Add(shiftA, Scale(b, -extent)), Add(shiftA, Scale(b, extent)), i == 0 ? PreviewInk.AxisV : PreviewInk.Plane));
            lines.Add(new PreviewLine(Add(shiftB, Scale(a, -extent)), Add(shiftB, Scale(a, extent)), i == 0 ? PreviewInk.AxisU : PreviewInk.Plane));
        }
        void Tube(RoutePoint start, RoutePoint end, PreviewInk ink, double tubeDiameter)
        {
            if (RouteGeometry.Distance(start, end) < 1e-6) return;
            lines.Add(new PreviewLine(start, end, ink));
            var tangent = Unit(Subtract(end, start));
            var side = Unit(Cross(tangent, Math.Abs(tangent.Z) > 0.9 ? Basis(1) : Basis(2)));
            var other = Cross(tangent, side);
            RoutePoint Ring(RoutePoint center, int i) => Add(center, Scale(Add(Scale(side, Math.Cos(i * Math.PI / 4)), Scale(other, Math.Sin(i * Math.PI / 4))), tubeDiameter / 2));
            for (var i = 0; i < 8; i++)
            {
                lines.Add(new PreviewLine(Ring(start, i), Ring(start, i + 1), ink));
                lines.Add(new PreviewLine(Ring(end, i), Ring(end, i + 1), ink));
                lines.Add(new PreviewLine(Ring(start, i), Ring(end, i), ink));
            }
        }
        for (var i = 1; i < points.Count; i++)
        {
            var segIndex = i - 1;
            var segInk = invalidSegments?.Contains(segIndex) == true
                ? PreviewInk.Invalid
                : warningSegments?.Contains(segIndex) == true
                    ? PreviewInk.Warning
                    : PreviewInk.Route;
            Tube(points[i - 1], points[i], segInk, segmentDiameters is not null && segIndex < segmentDiameters.Count ? segmentDiameters[segIndex] : diameterMm);
        }
        if (candidate is { } cursor && Finite(cursor))
            Tube(anchor, cursor, candidateInk ?? (candidateValid ? PreviewInk.Candidate : PreviewInk.Invalid), diameterMm);
        if (failedCorner is { } corner && Finite(corner))
        {
            var marker = Math.Max(120.0, diameterMm * 1.25);
            foreach (var axis in new[] { new RoutePoint(marker, 0, 0), new RoutePoint(0, marker, 0), new RoutePoint(0, 0, marker) })
                lines.Add(new PreviewLine(Subtract(corner, axis), Add(corner, axis), PreviewInk.Invalid));
        }
        return lines;
    }
}

public sealed class ViewportRouteDraft
{
    private readonly List<RoutePoint> _points;
    private readonly RoutePoint? _outward;
    private readonly RoutePoint? _branchAxis;
    private readonly bool _allow45Branch;
    private readonly bool _allowAnchorReset;
    public bool AwaitingAnchor { get; private set; }
    public int ClickedCount => AwaitingAnchor ? 0 : _points.Count;
    public bool CanCommit => !AwaitingAnchor && _points.Count >= 2;
    private readonly double _minimum;
    public IReadOnlyList<RoutePoint> Points => _points.AsReadOnly();
    public RoutePoint Anchor => _points[^1];
    public CompassShortcuts Compass { get; } = new();
    private ViewportPlane _plane = ViewportPlane.XY;
    private readonly ViewportPlane _initialPlane;
    private ViewportPlane? _lastDiagonal;
    private ViewportPlane _beforeTabPlane;
    public bool Diagonal45 { get; private set; }
    public void Toggle45()
    {
        var current = Plane;
        Compass.Select(null); _plane = current; Diagonal45 = !Diagonal45;
    }
    public ViewportPlane Plane => Compass.Direction is null ? _plane : ViewportPlanes.FromAxis(Compass.Plane);
    public void SelectPlane(ViewportPlane plane)
    {
        _ = ViewportPlanes.Frame(plane); Compass.Select(null); _plane = plane;
        if (ViewportPlanes.IsDiagonal(plane)) _lastDiagonal = plane;
    }
    public void CyclePlane(bool reverse, long timeMs)
    {
        _beforeTabPlane = Plane;
        var next = ViewportPlanes.Cycle(Plane, reverse);
        Compass.Cycle(reverse, timeMs); _plane = next;
    }
    public void CycleDiagonalPlane(bool reverse)
    {
        SelectPlane(ViewportPlanes.CycleDiagonal(_lastDiagonal ?? ViewportPlane.XY, reverse));
    }
    public bool TryLetter(char letter, long timeMs, RoutePoint? viewDirection = null)
    {
        if (letter is 'Q' or 'q')
        {
            if (!Compass.TryConsumePrefix(timeMs)) return false;
            _plane = _beforeTabPlane; Toggle45(); return true;
        }
        if (!Compass.TryLetter(letter, timeMs)) return false;
        Diagonal45 = false; // A direction or explicit Free command exits diagonal lock.
        if (letter is not ('F' or 'f'))
        {
            if (viewDirection is { } viewDir) Compass.EnsureVisiblePlane(viewDir);
            _plane = ViewportPlanes.FromAxis(Compass.Plane);
        }
        return true;
    }
    // Automatically aligns the working plane when the camera snaps to a flat ViewCube face
    // (Top/Bottom -> XY, Front/Back -> XZ, Right/Left -> YZ) while preserving any plane that
    // is already viewable (e.g. isometric 3D views).
    public bool EnsureFacingPlane(RoutePoint viewDirection, out ViewportPlane selected)
    {
        var previous = Plane;
        if (!ViewportPlanes.IsEdgeOn(Plane, viewDirection))
        {
            selected = Plane;
            return false;
        }
        if (Compass.EnsureVisiblePlane(viewDirection))
        {
            _plane = selected = ViewportPlanes.FromAxis(Compass.Plane);
        }
        else
        {
            Compass.Select(null);
            _plane = selected = ViewportPlanes.BestFacingPlane(viewDirection, _plane);
            if (ViewportPlanes.IsDiagonal(selected)) _lastDiagonal = selected;
        }
        // Snap an already accepted point straight onto the new plane, so the segment drawn so far
        // stays visible and continues from where the user sees it. Without this, clicking Front
        // mid-draft leaves the whole previous leg collapsed onto the screen point it was picked at,
        // which looks like "nothing I draw is visible". Point 0 is the anchor/connection origin and
        // is never moved; the last point only moves when it is not the anchor.
        if (_points.Count >= 2 && !AwaitingAnchor)
        {
            var oldFrame = ViewportPlanes.Frame(previous);
            var newFrame = ViewportPlanes.Frame(selected);
            if (oldFrame.Normal.X != newFrame.Normal.X || oldFrame.Normal.Y != newFrame.Normal.Y || oldFrame.Normal.Z != newFrame.Normal.Z)
                _points[^1] = ViewportPlanes.ProjectOnto(_points[^1], Anchor, selected);
        }
        return true;
    }
    public double SnapMm { get; private set; } = 250;
    public bool Ortho { get; set; } = true;

    public ViewportRouteDraft(RoutePoint start, RoutePoint? outward, double minimumMm, bool awaitingAnchor = false,
        RoutePoint? branchAxis = null, bool allow45Branch = false, ViewportPlane initialPlane = ViewportPlane.XY)
    {
        if (!double.IsFinite(minimumMm) || minimumMm <= 0 || !double.IsFinite(start.X) || !double.IsFinite(start.Y) || !double.IsFinite(start.Z))
            throw new ArgumentException("Invalid route anchor or minimum length.");
        _ = ViewportPlanes.Frame(initialPlane);
        _points = new List<RoutePoint> { start }; _outward = outward; _minimum = minimumMm;
        _branchAxis = branchAxis; _allow45Branch = allow45Branch && branchAxis is not null;
        if (awaitingAnchor && (outward is not null || branchAxis is not null)) throw new ArgumentException("Connected extensions already have a source anchor.");
        AwaitingAnchor = _allowAnchorReset = awaitingAnchor;
        _plane = _initialPlane = initialPlane;
    }
    public void SetSnap(double mm)
    {
        if (mm is not (50d or 100d or 250d or 500d or 1000d)) throw new ArgumentException("Choose a listed snap interval.");
        SnapMm = mm;
    }
    public RoutePoint Constrain(RoutePoint point)
    {
        var snapped = ViewportPlanes.Constrain(point, Anchor, Plane, SnapMm, Compass.Direction is null && Ortho, Compass.Direction is null && Diagonal45);
        if (Compass.Direction is { } direction) return CompassRouting.Constrain(snapped, Anchor, direction);
        // First branch segment: show the exact 90° tee / 45° wye direction that will
        // be created, so the accepted point is never silently re-angled at Create.
        return _branchAxis is { } axis && ClickedCount == 1
            ? BranchGeometry.SnapBranchPoint(axis, Anchor, snapped, _allow45Branch)
            : snapped;
    }
    public void Validate(RoutePoint candidate)
    {
        if (!double.IsFinite(candidate.X) || !double.IsFinite(candidate.Y) || !double.IsFinite(candidate.Z))
            throw new ArgumentException("Route coordinates must be finite.");
        if (AwaitingAnchor) return;
        var delta = ViewportGeometry.Subtract(candidate, _points[0]);
        if (Math.Abs(delta.X) > 100000 || Math.Abs(delta.Y) > 100000 || Math.Abs(delta.Z) > 100000)
            throw new ArgumentException("Keep this experimental preview within 100 m of the route start.");
        var normalized = RouteGeometry.Normalize(_points.Append(candidate).ToList(), _minimum);
        if (_branchAxis is { } axis) BranchGeometry.ValidateBranchAngle(axis, ViewportGeometry.Subtract(normalized[1], normalized[0]), _allow45Branch);
        if (_outward is { } outward)
            RouteGeometry.ClassifyStartConnection(outward, ViewportGeometry.Subtract(normalized[1], normalized[0]));
    }
    public void Accept(RoutePoint candidate)
    {
        Validate(candidate);
        if (AwaitingAnchor) { _points[0] = candidate; AwaitingAnchor = false; }
        else _points.Add(candidate);
    }
    // Adopt an externally generated route (suggestion routing) atomically: the anchor is
    // kept, every point is validated exactly as if it had been clicked, and a rejected
    // list leaves the previous draft untouched.
    public void Replace(IReadOnlyList<RoutePoint> points)
    {
        if (points is null || points.Count < 2)
            throw new ArgumentException("A suggested route needs at least a start and an end point.");
        if (AwaitingAnchor) throw new ArgumentException("Place the route start before adopting a suggestion.");
        if (RouteGeometry.Distance(points[0], _points[0]) > 1e-6)
            throw new ArgumentException("A suggested route must start at this draft's anchor.");
        var previous = _points.ToArray();
        _points.Clear(); _points.Add(previous[0]);
        try
        {
            foreach (var point in points.Skip(1))
            {
                Validate(point);
                _points.Add(point);
            }
        }
        catch
        {
            _points.Clear(); _points.AddRange(previous);
            throw;
        }
    }
    public void Undo()
    {
        if (_points.Count > 1) _points.RemoveAt(_points.Count - 1);
        else if (_allowAnchorReset)
        {
            AwaitingAnchor = true; SelectPlane(_initialPlane);
        }
    }
}
