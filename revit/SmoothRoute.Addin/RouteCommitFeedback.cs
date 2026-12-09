namespace SmoothRoute;

// Independent of Revit and pointer activity: a rejected Create must stay visible
// until a deliberate draft edit or another Create attempt, not the next mouse move.
public sealed class RouteCommitFeedback
{
    public string? Error { get; private set; }
    public string? Details { get; private set; }
    public RoutePoint? FailedPointMm { get; private set; }

    public void Clear()
    {
        Error = null;
        Details = null;
        FailedPointMm = null;
    }

    public void Reject(Exception exception, string context)
    {
        Error = "Create did not complete. Draft retained. " + exception.Message;
        Details = context + "\n\n" + exception;
        FailedPointMm = ExtractFailedPoint(exception);
    }

    private static RoutePoint? ExtractFailedPoint(Exception? exception)
    {
        for (var cur = exception; cur is not null; cur = cur.InnerException)
            if (cur is RouteBuildException { FailedPointMm: { } point })
                return point;
        return null;
    }

    public string Status(string message, string cursorMessage) =>
        Error ?? (string.IsNullOrEmpty(cursorMessage) ? message : cursorMessage);
}
