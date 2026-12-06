namespace SmoothRoute;

// Pure destination snapping. Explicit object snaps override the grid, never invent a dogleg.
public static class DestinationGeometry
{
    public static RoutePoint PerpendicularFoot(RoutePoint start, RoutePoint end, RoutePoint anchor,
        RoutePoint pickedCentre, double endClearanceMm, double pickToleranceMm)
    {
        var axis = ViewportGeometry.Subtract(end, start);
        var length = RouteGeometry.Distance(start, end);
        if (!double.IsFinite(length) || length <= 2 * endClearanceMm ||
            !double.IsFinite(endClearanceMm) || endClearanceMm <= 0 ||
            !double.IsFinite(pickToleranceMm) || pickToleranceMm <= 0)
            throw new ArgumentException("Choose a longer destination run with positive snap/endpoint clearance.");
        var unit = ViewportGeometry.Scale(axis, 1 / length);
        var distance = ViewportGeometry.Dot(ViewportGeometry.Subtract(anchor, start), unit);
        if (!double.IsFinite(distance) || distance < endClearanceMm || distance > length - endClearanceMm)
            throw new ArgumentException("The perpendicular finish falls too close to a destination end. Move/undo the last route point, or snap to its open end instead.");
        var foot = ViewportGeometry.Add(start, ViewportGeometry.Scale(unit, distance));
        if (!double.IsFinite(RouteGeometry.Distance(foot, pickedCentre)) || RouteGeometry.Distance(foot, pickedCentre) > pickToleranceMm)
            throw new ArgumentException("Pick near the perpendicular projection of your last point onto the main. Move/undo the last point to choose a different branch position; no automatic dogleg is inserted.");
        BranchGeometry.ValidatePerpendicular(axis, ViewportGeometry.Subtract(anchor, foot));
        return foot;
    }
}
