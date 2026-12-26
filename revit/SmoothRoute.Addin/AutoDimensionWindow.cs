using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace SmoothRoute;

// Settings dialog for Auto Dimension. Edits the supplied AutoDimensionSettings
// in place; Revit changes happen only after ShowDialog returns true (the
// command runs the builder). Validation is live: the status line explains the
// first problem and Create stays disabled until the settings are valid.
internal sealed class AutoDimensionWindow : Window
{
    private readonly AutoDimensionSettings _settings;
    private readonly TextBox _styleName = new() { MinWidth = 260 };
    private readonly ComboBox _fontFamily = new() { IsEditable = true, MinWidth = 260 };
    private readonly TextBox _fontSize = new() { Width = 80 };
    private readonly CheckBox _ducts = new() { Content = "Ducts" };
    private readonly CheckBox _ductFittings = new() { Content = "Duct fittings" };
    private readonly CheckBox _ductAccessories = new() { Content = "Duct accessories" };
    private readonly CheckBox _pipes = new() { Content = "Pipes" };
    private readonly CheckBox _pipeFittings = new() { Content = "Pipe fittings" };
    private readonly CheckBox _pipeAccessories = new() { Content = "Pipe accessories" };
    private readonly CheckBox _dimensionX = new() { Content = "X — to nearest vertical grid" };
    private readonly CheckBox _dimensionY = new() { Content = "Y — to nearest horizontal grid" };
    private readonly RadioButton _activeView = new() { Content = "Active plan view", IsChecked = true };
    private readonly RadioButton _allViews = new() { Content = "All plan views" };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _create = new() { Content = "Create dimensions", IsDefault = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) };

    public AutoDimensionWindow(nint owner, AutoDimensionSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Title = "SmoothRoute — Auto Dimension";
        Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _ = new WindowInteropHelper(this) { Owner = owner };

        var panel = new StackPanel { Margin = new Thickness(16) };
        Content = panel;

        panel.Children.Add(Heading("Dimension style"));
        panel.Children.Add(Field("Style name", _styleName));
        _styleName.Text = settings.StyleName;
        _styleName.ToolTip = "Name of the project dimension type to create (or reuse when font and size already match).";

        foreach (var family in Fonts.SystemFontFamilies.OrderBy(family => family.Source, StringComparer.OrdinalIgnoreCase))
            _fontFamily.Items.Add(family.Source);
        if (!_fontFamily.Items.Contains(settings.FontFamily))
            _fontFamily.Items.Insert(0, settings.FontFamily);
        _fontFamily.Text = settings.FontFamily;
        panel.Children.Add(Field("Font", _fontFamily));

        _fontSize.Text = settings.FontSizeMm.ToString("0.##", CultureInfo.InvariantCulture);
        var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        sizeRow.Children.Add(new TextBlock { Text = "Font size (mm)", Width = 110, VerticalAlignment = VerticalAlignment.Center });
        sizeRow.Children.Add(_fontSize);
        panel.Children.Add(sizeRow);

        panel.Children.Add(Heading("Elements to dimension"));
        var categories = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var box in new[] { _ducts, _ductFittings, _ductAccessories, _pipes, _pipeFittings, _pipeAccessories })
        {
            box.Margin = new Thickness(0, 0, 14, 4);
            categories.Children.Add(box);
        }
        _ducts.IsChecked = settings.IncludeDucts;
        _ductFittings.IsChecked = settings.IncludeDuctFittings;
        _ductAccessories.IsChecked = settings.IncludeDuctAccessories;
        _pipes.IsChecked = settings.IncludePipes;
        _pipeFittings.IsChecked = settings.IncludePipeFittings;
        _pipeAccessories.IsChecked = settings.IncludePipeAccessories;
        panel.Children.Add(categories);

        panel.Children.Add(Heading("Dimensions"));
        _dimensionX.IsChecked = settings.DimensionX;
        _dimensionY.IsChecked = settings.DimensionY;
        panel.Children.Add(_dimensionX);
        panel.Children.Add(_dimensionY);

        panel.Children.Add(Heading("Views"));
        _allViews.IsChecked = settings.AllPlanViews;
        _activeView.IsChecked = !settings.AllPlanViews;
        panel.Children.Add(_activeView);
        panel.Children.Add(_allViews);

        panel.Children.Add(new TextBlock
        {
            Text = "Detects the selected elements visible in the target plan view(s) and places native dimensions from each element's centerline to the nearest grid: X to vertical grids, Y to horizontal grids. " +
                "The style name, font and font size are saved as a project dimension type; an exact or numeric-suffixed type from the same naming scheme is reused only when its font and size already match, otherwise a new unique type is created. " +
                "One Undo removes all created dimensions and any new dimension type.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        });
        panel.Children.Add(_status);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        _create.Click += (_, _) => { if (Apply()) DialogResult = true; };
        buttons.Children.Add(_create);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) });
        panel.Children.Add(buttons);

        foreach (var control in new Control[] { _styleName, _fontFamily, _fontSize, _ducts, _ductFittings, _ductAccessories, _pipes, _pipeFittings, _pipeAccessories, _dimensionX, _dimensionY, _activeView, _allViews })
        {
            control.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Validate()), true);
            control.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => Validate()));
            control.AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => Validate()));
        }
        _fontFamily.SelectionChanged += (_, _) => Validate();
        Validate();
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6)
    };

    private static StackPanel Field(string label, Control control)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        row.Children.Add(new TextBlock { Text = label, Width = 110, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(control);
        return row;
    }

    private bool Apply()
    {
        if (Validate() is not null) return false;
        _settings.StyleName = _styleName.Text.Trim();
        _settings.FontFamily = _fontFamily.Text.Trim();
        _settings.FontSizeMm = double.Parse(_fontSize.Text.Trim(), CultureInfo.InvariantCulture);
        _settings.IncludeDucts = _ducts.IsChecked == true;
        _settings.IncludeDuctFittings = _ductFittings.IsChecked == true;
        _settings.IncludeDuctAccessories = _ductAccessories.IsChecked == true;
        _settings.IncludePipes = _pipes.IsChecked == true;
        _settings.IncludePipeFittings = _pipeFittings.IsChecked == true;
        _settings.IncludePipeAccessories = _pipeAccessories.IsChecked == true;
        _settings.DimensionX = _dimensionX.IsChecked == true;
        _settings.DimensionY = _dimensionY.IsChecked == true;
        _settings.AllPlanViews = _allViews.IsChecked == true;
        return true;
    }

    private string? Validate()
    {
        var draft = _settings.Clone();
        draft.StyleName = _styleName.Text;
        draft.FontFamily = _fontFamily.Text;
        draft.FontSizeMm = double.TryParse(_fontSize.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var size)
            ? size : double.NaN;
        draft.IncludeDucts = _ducts.IsChecked == true;
        draft.IncludeDuctFittings = _ductFittings.IsChecked == true;
        draft.IncludeDuctAccessories = _ductAccessories.IsChecked == true;
        draft.IncludePipes = _pipes.IsChecked == true;
        draft.IncludePipeFittings = _pipeFittings.IsChecked == true;
        draft.IncludePipeAccessories = _pipeAccessories.IsChecked == true;
        draft.DimensionX = _dimensionX.IsChecked == true;
        draft.DimensionY = _dimensionY.IsChecked == true;
        var error = draft.Validate();
        _status.Text = error ?? string.Empty;
        _status.Foreground = error is null ? Brushes.Black : Brushes.DarkRed;
        _create.IsEnabled = error is null;
        return error;
    }
}
