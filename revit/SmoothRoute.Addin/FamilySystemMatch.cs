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
    // Classifications that mean "this port has not chosen one", in key form (see Key).
    private static readonly string[] Unassigned = { "undefined", "systemtypeundefined", "global", "fitting" };

    // Revit exposes one classification through more than one enum and spelling: a system type
    // reports "Return.Hydronic" while a connector reports "HydronicReturn". So compare the words
    // in any order, ignoring punctuation, spacing and case; "Return.Hydronic" and "HydronicReturn"
    // both become "hydronicreturn", while "HydronicSupply" stays "hydronicsupply" and is still a
    // different classification.
    internal static string Key(string value) =>
        string.Join(string.Empty, Words(value).OrderBy(w => w, StringComparer.Ordinal));

    private static IEnumerable<string> Words(string value)
    {
        var words = new List<string>();
        var current = new System.Text.StringBuilder();
        void Flush()
        {
            if (current.Length == 0) return;
            words.Add(current.ToString());
            current.Clear();
        }
        char? previous = null;
        foreach (var c in value)
        {
            if (!char.IsLetterOrDigit(c)) { Flush(); previous = null; continue; }
            // Camel case is a word break too: "HydronicReturn" is two words, not one. An all-caps
            // run is not, so only break when the previous letter was lower case.
            if (current.Length > 0 && char.IsUpper(c) && previous is { } p && !char.IsUpper(p)) Flush();
            current.Append(char.ToLowerInvariant(c));
            previous = c;
        }
        Flush();
        return words;
    }

    internal static bool Same(string expected, string actual) => Key(expected) == Key(actual);

    // Would a port with this classification accept a route of that system type? An unclassified
    // (or Global/Fitting) port takes whatever the user routes to it; a concrete one only its own.
    public static bool PortAcceptsType(string portClassification, string typeClassification) =>
        IsUnassigned(portClassification) || portClassification is "Global" or "Fitting" ||
        Same(portClassification, typeClassification);

    public static bool IsUnassigned(string actual) => Unassigned.Contains(Key(actual));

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
