namespace SmoothRoute;

// Is a family (equipment) connector's system classification compatible with the route we are
// about to connect to it? Deliberately Revit-free so the rule can be tested headlessly; the
// callers pass the names Revit reports.
//
// A mechanical-equipment connector very often has no classification of its own
// ("UndefinedSystemType"): the family leaves it open and Revit gives the equipment the
// classification of the run it is connected to. That is not a mismatch — it is the normal case
// for a fan coil, pump, coil or terminal unit, and a chilled/condenser water return (CHWR/CWR)
// run picks up an unclassified coil port exactly the same way. Refusing it also refused the
// connection the user asked for. Only a *different, concrete* classification is a real conflict,
// because joining the two would put a Return run on a Supply port.
internal static class FamilySystemMatch
{
    // Classifications that mean "this port has not chosen one", in normalized form.
    private static readonly string[] Unassigned = { "undefinedsystemtype", "undefined", "global", "fitting" };

    // Revit exposes the same classification through more than one enum, spelled differently
    // ("Return.Hydronic" from a system type, "HydronicReturn" from a connector), so compare the
    // words and ignore punctuation, case and spacing.
    internal static string Normalize(string value)
    {
        var kept = new List<char>(value.Length);
        foreach (var c in value)
            if (char.IsLetterOrDigit(c)) kept.Add(char.ToLowerInvariant(c));
        return new string(kept.ToArray());
    }

    private static bool Same(string expected, string actual) => Normalize(expected) == Normalize(actual);

    public static bool IsUnassigned(string actual) => Unassigned.Contains(Normalize(actual));

    public static bool Accepts(string? expected, string actual) =>
        !string.IsNullOrWhiteSpace(expected) && (Same(expected, actual) || IsUnassigned(actual));

    // One sentence naming the fix, used verbatim in the exception the user sees.
    public static string Explain(string? expected, string actual) => string.IsNullOrWhiteSpace(expected)
        ? "The route's system type has no usable classification, so a family port cannot be matched against it. Choose a route system type with a classification first."
        : Same(expected, actual)
            ? string.Empty
            : IsUnassigned(actual)
                ? $"The equipment port has no system classification of its own ({actual}); it adopts the route's {expected} when connected, which is what this route wants."
                : $"The equipment port is classified {actual} but the route is {expected}. Connect it to a {actual} route, or change the port's classification in the family.";
}
