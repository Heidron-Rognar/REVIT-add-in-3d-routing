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
        var create3D = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.ViewportCreate", "3D\nRoute", typeof(App).Assembly.Location, typeof(ViewportCreateCommand).FullName!));
        create3D.ToolTip = "Start a new standalone pipe or duct directly in an orthographic 3D view.";
        create3D.LongDescription = "Choose route properties, level and start offset, then click the start point in the 3D viewport. " +
            "No existing pipe or native work plane is required; no automatic connection is made. " +
            "Tab changes main planes; Tab+Space selects 45-degree planes. Hold Space to pan, Space+Shift with middle-drag to orbit. " +
            "Create commits accepted points immediately, without an extra confirmation. Duct wireframes are nominal round guides only.";
        var viewport = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.ViewportExtend", "3D\nExtend", typeof(App).Assembly.Location, typeof(ViewportRouteCommand).FullName!));
        viewport.ToolTip = "Route from an open pipe end or create a 90-degree mid-pipe tee in an orthographic 3D view.";
        viewport.LongDescription = "Choose open-end extension or mid-pipe 90-degree tee, then pick a straight pipe in a 3D view. Click route points over your model; Tab switches planes. " +
            "DirectContext3D draws the draft and active plane without creating model elements. " +
            "Hold Space and middle-drag to pan; Space+Shift and middle-drag to orbit; Space+wheel to zoom. Release Space and mouse buttons to keep routing. Tab cycles XY/XZ/YZ; Tab then Space cycles 45-degree diagonal/sloped planes. Create commits clicked points immediately, without an extra review or confirmation. Original commands remain available as fallbacks.";
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        try { ViewportRouteSession.Current?.StopInApi(false); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError("SmoothRoute shutdown: " + ex); }
        return Result.Succeeded;
    }
}
