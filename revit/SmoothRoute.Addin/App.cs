using Autodesk.Revit.UI;

namespace SmoothRoute;

public sealed class App : IExternalApplication
{
    public Result OnStartup(UIControlledApplication application)
    {
        // Use the built-in Add-Ins tab so no custom tab needs to be created.
        var panel = application.CreateRibbonPanel("SmoothRoute");
        var button = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.CreateRoute", "Create\nRoute",
            typeof(App).Assembly.Location, typeof(RouteCommand).FullName!));
        button.ToolTip = "Create a pipe or duct route from work-plane picks or 3D offsets.";
        button.LongDescription = "Choose a system, type, level and size. Pick a horizontal route " +
            "or use the Tab plane routing pad / XYZ offsets for a 3D route. " +
            "Uses the project's loaded elbow fittings; does not avoid obstacles automatically.";
        var extend = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.ExtendPipe", "Extend\nPipe", typeof(App).Assembly.Location, typeof(ExtendPipeCommand).FullName!));
        extend.ToolTip = "Extend the selected open end of an existing straight pipe.";
        extend.LongDescription = "Select a pipe near an open end, then define the extension route. " +
            "Use the focused Tab routing pad to cycle XY/XZ/YZ planes, or Tab then N/S/E/W/U/D to lock an internal-axis direction (not Revit model-view Tab). " +
            "Inherits the source type, system and diameter. Uses a union for a straight extension or an elbow for a turn. " +
            "No mid-pipe tees, linked pipes, or connections to a second existing pipe.";
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;
}
