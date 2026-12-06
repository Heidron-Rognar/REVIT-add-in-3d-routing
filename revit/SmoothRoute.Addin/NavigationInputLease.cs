using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SmoothRoute;

// Short-lived UI-thread-only keyboard filter: suppress only Space in Revit's main window
// while our hold gesture owns it. Never a global hook, mouse hook, input injection or key logger.
// This prevents held-Space autorepeat invoking native Revit commands after the overlay hides.
internal sealed class NavigationInputLease : IDisposable
{
    private const int Space = 0x20;
    private readonly IntPtr _mainWindow;
    private readonly HookProc _callback;
    private IntPtr _hook;
    private readonly HoldNavigationState _state = new();
    public bool IsHolding => _state.IsHolding;
    public bool CanResume => GetForegroundWindow() == _mainWindow && !Down(Space) && !MouseDown;
    private static bool MouseDown => Down(0x01) || Down(0x02) || Down(0x04) || Down(0x05) || Down(0x06);
    public NavigationInputLease(IntPtr mainWindow) { _mainWindow = mainWindow; _callback = Filter; }

    public void Begin()
    {
        Stop();
        if (_hook != IntPtr.Zero) throw new InvalidOperationException("The previous Space filter could not be removed. Cancel and restart the routing session.");
        _hook = SetWindowsHookEx(2 /* WH_KEYBOARD, this thread only */, _callback, IntPtr.Zero, GetCurrentThreadId());
        if (_hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not enable scoped Space navigation.");
        _state.Begin();
    }
    public HoldNavigationAction Poll()
    {
        var result = _state.Update(Down(Space), MouseDown,
            GetForegroundWindow() == _mainWindow);
        if (result != HoldNavigationAction.None) Stop();
        return result;
    }
    private IntPtr Filter(int code, IntPtr key, IntPtr data)
    {
        if (code >= 0 && _state.IsHolding && key.ToInt64() == Space && GetForegroundWindow() == _mainWindow)
            return new IntPtr(1);
        return CallNextHookEx(_hook, code, key, data);
    }
    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    public void Stop()
    {
        _state.Stop();
        if (_hook == IntPtr.Zero) return;
        // If removal fails, keep the handle for a retry; the callback now passes every key.
        if (UnhookWindowsHookEx(_hook)) _hook = IntPtr.Zero;
        else System.Diagnostics.Trace.TraceError("SmoothRoute Space filter removal failed: Win32 " + Marshal.GetLastWin32Error());
    }
    public void Dispose()
    {
        Stop();
        // Keep a failed-to-remove callback alive rather than leave a dangling unmanaged pointer.
        if (_hook != IntPtr.Zero && !FailedRemovalRoots.Contains(this)) FailedRemovalRoots.Add(this);
    }
    private static readonly List<NavigationInputLease> FailedRemovalRoots = new();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr HookProc(int code, IntPtr key, IntPtr data);
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr key, IntPtr data);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
