namespace SmoothRoute;

// Esc at the dialog-free Smart start pick is the one ambiguous gesture: it can mean "I did not
// find my run yet" or "I actually wanted a standalone New route". Asking every time would turn a
// cancel into a dialog, so the answer is remembered for the session and asked at most once:
//   Unasked        -> first Esc offers the choice (Yes / No / always remember)
//   AskAgain       -> a later Esc offers it again
//   NewRouteOnEsc  -> Esc starts a standalone route without asking
//   Never          -> Esc just cancels
// The explicit 3D Routing drop-down entries never consult this; they stay deterministic.
internal enum EscStartPreference { Unasked, AskAgain, NewRouteOnEsc, Never }

internal static class StartPreference
{
    // Set by ViewportRouteCommand when the user chose "always start a New Route on Esc", and by
    // the ribbon's explicit New route entry when the user wants to stop being offered it.
    public static EscStartPreference Esc { get; set; } = EscStartPreference.Unasked;

    // Reset between commands so a remembered "never" survives the session but a one-off
    // "not now" is not sticky.
    public static bool HasOfferedThisSession { get; set; }
}
