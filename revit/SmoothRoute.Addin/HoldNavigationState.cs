namespace SmoothRoute;

public enum HoldNavigationAction { None, ResumeRouting, Suspend }

// Pure input state, independent of Win32 and Revit. Never resume over another app/dialog,
// and never reclaim capture halfway through a mouse drag, even if Space is released first.
public sealed class HoldNavigationState
{
    public bool IsHolding { get; private set; }
    public void Begin() => IsHolding = true;
    public void Stop() => IsHolding = false;
    public HoldNavigationAction Update(bool spaceDown, bool mouseDown, bool mainWindowForeground)
    {
        if (!IsHolding) return HoldNavigationAction.None;
        if (!mainWindowForeground) { Stop(); return HoldNavigationAction.Suspend; }
        if (spaceDown || mouseDown) return HoldNavigationAction.None;
        Stop(); return HoldNavigationAction.ResumeRouting;
    }
}
