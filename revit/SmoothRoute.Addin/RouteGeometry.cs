using System.Globalization;

namespace SmoothRoute;

// Revit-independent parsing and route validation; all coordinates here are millimetres.
public readonly record struct RoutePoint(double X, double Y, double Z);

public enum StartFittingKind { Union, Elbow }

public static class RouteGeometry
{
    public static StartFittingKind ClassifyStartConnection(RoutePoint outward, RoutePoint routeDirection)
    {
        static RoutePoint Unit(RoutePoint vector)
        {
            var length = Distance(new RoutePoint(0, 0, 0), vector);
            if (!double.IsFinite(length) || length <= 1e-12)
                throw new ArgumentException("Connection directions must be finite and non-zero.");
            return new RoutePoint(vector.X / length, vector.Y / length, vector.Z / length);
        }
        var a = Unit(outward);
        var b = Unit(routeDirection);
        var dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        if (dot < -1 + 1e-8)
            throw new ArgumentException("The first segment doubles back into the existing source. Route outward or turn away from its open end.");
        return dot > 1 - 1e-8 ? StartFittingKind.Union : StartFittingKind.Elbow;
    }

    public const int MaxPoints = 200;

    public static IReadOnlyList<RoutePoint> ParseOffsets(string text)
    {
        var lines = text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 2 || lines.Length > MaxPoints)
            throw new ArgumentException($"Enter between 2 and {MaxPoints} XYZ rows.");

        var result = new List<RoutePoint>();
        for (var i = 0; i < lines.Length; i++)
        {
            var parts = lines[i].Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 3)
                throw new ArgumentException($"Row {i + 1}: expected X, Y, Z in millimetres.");
            var numbers = new double[3];
            for (var j = 0; j < 3; j++)
            {
                if (!double.TryParse(parts[j], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[j]) ||
                    !double.IsFinite(numbers[j]))
                    throw new ArgumentException($"Row {i + 1}: use finite numbers and a decimal point, e.g. 1500.5.");
            }
            result.Add(new RoutePoint(numbers[0], numbers[1], numbers[2]));
        }
        if (result[0] != new RoutePoint(0, 0, 0))
            throw new ArgumentException("The first XYZ row must be 0, 0, 0 (the picked anchor).");
        return result;
    }

    public static IReadOnlyList<RoutePoint> Normalize(IReadOnlyList<RoutePoint> points, double minimumLength)
    {
        if (points.Count < 2 || points.Count > MaxPoints)
            throw new ArgumentException($"A route needs 2 to {MaxPoints} points.");
        if (!double.IsFinite(minimumLength) || minimumLength <= 0)
            throw new ArgumentException("Minimum segment length must be positive.");
        var result = new List<RoutePoint>();
        foreach (var point in points)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z))
                throw new ArgumentException("Route coordinates must be finite.");
            if (result.Count > 0 && Distance(result[^1], point) < minimumLength)
                throw new ArgumentException($"A route segment is shorter than {minimumLength:0.##} mm. Remove duplicate or nearby points.");
            while (result.Count >= 2)
            {
                var a = result[^2];
                var b = result[^1];
                var ab = Distance(a, b);
                var bc = Distance(b, point);
                var dot = ((b.X - a.X) / ab) * ((point.X - b.X) / bc) +
                          ((b.Y - a.Y) / ab) * ((point.Y - b.Y) / bc) +
                          ((b.Z - a.Z) / ab) * ((point.Z - b.Z) / bc);
                if (dot < -1 + 1e-10)
                    throw new ArgumentException("A route doubles back on itself. Remove the reversing point.");
                if (dot < 1 - 1e-10) break;
                result.RemoveAt(result.Count - 1); // Merge consecutive straight segments.
            }
            result.Add(point);
        }
        return result;
    }

    public static double Distance(RoutePoint a, RoutePoint b)
    {
        var x = b.X - a.X;
        var y = b.Y - a.Y;
        var z = b.Z - a.Z;
        return Math.Sqrt(x * x + y * y + z * z);
    }
}
