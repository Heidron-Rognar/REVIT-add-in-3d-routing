namespace SmoothRoute;

// Esc at the dialog-free Smart start pick is ambiguous: it can mean "I did not find my run yet" or
// "I actually wanted a standalone New route". The default is to ASK every time, because silently
// deciding either way is what makes the command feel unresponsive.
//
// The user can opt out of the question from the dialog itself:
//   Ask              -> ask on every Esc (default)
//   NewRouteOnEsc    -> remembered "stop asking, always start a New route"
//   Never            -> remembered "stop asking, Esc just cancels"
// The explicit 3D Routing drop-down entries never consult this; they stay deterministic.
internal enum EscStartPreference { Ask, NewRouteOnEsc, Never }

internal static class StartPreference
{
    // Session-scoped, like the rest of the routing options: nothing is persisted to disk, so a
    // restart always returns to Ask.
    public static EscStartPreference Esc { get; set; } = EscStartPreference.Ask;

    // Set by the ribbon or by the offer dialog, never touched by the pick itself.
    public static bool AsksEveryTime => Esc == EscStartPreference.Ask;

    public static void StopAsking(EscStartPreference preference)
    {
        if (preference == EscStartPreference.Ask) return;
        Esc = preference;
    }
}
