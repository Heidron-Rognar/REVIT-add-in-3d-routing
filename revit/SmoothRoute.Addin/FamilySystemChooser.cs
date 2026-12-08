using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

// Which piping/HVAC system type should this equipment route use?
//
// A family connector is usually left unclassified, so the *project* has to supply the system type.
// Picking the first type in the collector would silently route a coil into CHWS when the user meant
// CHWR, so when more than one type could fit, the user chooses - once per equipment start, and the
// answer is remembered for the next one. When the port is concretely classified (or the project has
// a single candidate) there is nothing to ask and no window appears.
internal static class FamilySystemChooser
{
    internal sealed record Choice(ElementId Id, string Label);

    public static IReadOnlyList<Choice> Candidates(Document document, FamilyConnectorPick pick)
    {
        if (pick.IsConduit) return Array.Empty<Choice>(); // conduits carry no piping/HVAC system type
        if (pick.AssignedSystemTypeId is { } assigned && document.GetElement(assigned) is { } assignedElement)
            return new[] { new Choice(assigned, Describe(assignedElement)) };
        // Explicit type, not var: this list is reassigned below, and the method returns an
        // IReadOnlyList, so an IEnumerable would not convert (CS0266).
        Choice[] all = SystemTypes(document, pick.IsPipe)
            .Select(element => new Choice(element.Id, Describe(element)))
            .ToArray();
        // A project can hold several types with the same name (CHWR, CHWR 2). Only those get the
        // element id appended, so a duplicate is still tellable apart in the list.
        var repeated = all.GroupBy(c => c.Label, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (repeated.Count > 0)
            all = all.Select(c => repeated.Contains(c.Label) ? c with { Label = c.Label + " · id " + c.Id.Value } : c).ToArray();
        // A concrete classification narrows the list; an unclassified/Global/Fitting port accepts any.
        if (pick.Classification is "Global" or "Fitting" || FamilySystemMatch.IsUnassigned(pick.Classification)) return all;
        var matching = all.Where(choice => document.GetElement(choice.Id) is { } element &&
            FamilySystemMatch.PortAcceptsType(pick.Classification, ClassificationOf(element))).ToArray();
        return matching.Length > 0 ? matching : all;
    }

    // True with the system type the user settled on (or the only candidate), false when the user
    // cancelled - the caller then cancels the draft start and creates nothing. Deliberately no
    // exception: Autodesk's OperationCanceledException has no parameterless constructor, and this
    // path must not depend on guessing a Revit API signature.
    public static bool TryAsk(Document document, FamilyConnectorPick pick, ElementId? preferred, IntPtr owner, out ElementId? systemType)
    {
        systemType = null;
        var candidates = Candidates(document, pick);
        if (candidates.Count == 0) return true;
        var chosen = candidates.FirstOrDefault(c => c.Id == preferred) ?? candidates[0];
        if (candidates.Count == 1) { systemType = chosen.Id; return true; }
        var list = new ListBox
        {
            ItemsSource = candidates,
            DisplayMemberPath = nameof(Choice.Label),
            SelectedItem = chosen,
            Margin = new Thickness(12),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        // Type-ahead on the visible label, so "CHWR" then Enter picks it without the mouse.
        TextSearch.SetTextPath(list, nameof(Choice.Label));
        var root = new DockPanel { LastChildFill = true };
        var instruction = new TextBlock
        {
            Text = "This equipment port does not fix a system classification by itself, so choose the " +
                (pick.IsPipe ? "piping" : "HVAC") +
                " system type this route belongs to (for example CHWR or CHWS). The size, level and category still come from the port; this only decides the system. " +
                "Type the first letters of a name to jump to it, then press Enter. The choice is remembered for the next equipment start.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12)
        };
        DockPanel.SetDock(instruction, Dock.Top);
        root.Children.Add(instruction);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8)
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        // The list must be the LAST child: a DockPanel gives the rest of the window to its last
        // child. Without this the window shows only the text and two stretched buttons - the list
        // is there but has no room, which is exactly how this shipped once.
        root.Children.Add(list);
        var window = new Window
        {
            Title = "SmoothRoute — choose the route system type",
            Width = 640, Height = 380, MinWidth = 480, MinHeight = 300,
            Content = root, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        _ = new WindowInteropHelper(window) { Owner = owner };
        var accept = new Button { Content = "Use this system type", IsDefault = true, MinWidth = 160, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(4) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(4) };
        accept.Click += (_, _) => window.DialogResult = true;
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is Choice) window.DialogResult = true; };
        // Typing must land on the list for the type-ahead to work at all.
        window.Loaded += (_, _) => list.Focus();
        buttons.Children.Add(accept);
        buttons.Children.Add(cancel);
        if (window.ShowDialog() != true) return false;
        systemType = list.SelectedItem is Choice choice ? choice.Id : null;
        return true;
    }

    private static IEnumerable<Element> SystemTypes(Document document, bool pipe) =>
        new FilteredElementCollector(document).OfClass(pipe ? typeof(PipingSystemType) : typeof(MechanicalSystemType))
            .Cast<Element>().OrderBy(element => element.Name, StringComparer.OrdinalIgnoreCase);

    private static string ClassificationOf(Element element) =>
        (element as PipingSystemType)?.SystemClassification.ToString()
        ?? (element as MechanicalSystemType)?.SystemClassification.ToString() ?? "";

    private static string Describe(Element element) => element.Name + " · " + ClassificationOf(element);
}
