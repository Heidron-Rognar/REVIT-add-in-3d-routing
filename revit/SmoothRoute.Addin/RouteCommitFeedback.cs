namespace SmoothRoute;

// Independent of Revit and pointer activity: a rejected Create must stay visible
// until a deliberate draft edit or another Create attempt, not the next mouse move.
public sealed class RouteCommitFeedback
{
    public string? Error { get; private set; }
    public string? Details { get; private set; }

    public void Clear()
    {
        Error = null;
        Details = null;
    }

    public void Reject(Exception exception, string context)
    {
        Error = "Create did not complete. Draft retained. " + exception.Message;
        Details = context + "\n\n" + exception;
    }

    public string Status(string message, string cursorMessage) =>
        Error ?? (string.IsNullOrEmpty(cursorMessage) ? message : cursorMessage);
}
