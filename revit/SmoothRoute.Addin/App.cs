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
        RibbonImages.Apply(button, RibbonIcon.CreateRoute);
        button.ToolTip = "Create a pipe, duct or conduit route from work-plane picks or 3D offsets.";
        button.LongDescription = "Choose type, level and size (plus a system for pipes/ducts). Pick a horizontal route " +
            "or use the Tab plane routing pad / XYZ offsets for a 3D route. " +
            "Uses the project's loaded elbow fittings; does not avoid obstacles automatically.";
        var extend = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.ExtendPipe", "Extend\nPipe", typeof(App).Assembly.Location, typeof(ExtendPipeCommand).FullName!));
        RibbonImages.Apply(extend, RibbonIcon.ExtendPipe);
        extend.ToolTip = "Extend the selected open end of an existing straight pipe.";
        extend.LongDescription = "Select a pipe near an open end, then define the extension route. " +
            "Use the focused Tab routing pad to cycle XY/XZ/YZ planes, or Tab then N/S/E/W/U/D to lock an internal-axis direction (not Revit model-view Tab). " +
            "Inherits the source type, system and diameter. Uses a union for a straight extension or an elbow for a turn. " +
            "No mid-pipe tees, linked pipes, or connections to a second existing pipe.";
        // Retain the existing command ID for open-end users' shortcut/custom ribbon bindings.
        // The separate 3D Route button is replaced by this single entry point.
        var viewport = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.ViewportExtend", "3D\nRouting", typeof(App).Assembly.Location, typeof(ViewportRouteCommand).FullName!));
        RibbonImages.Apply(viewport, RibbonIcon.Routing3D);
        viewport.ToolTip = "Start a new route, connect an open pipe/duct/conduit end, or branch along a main in one 3D workflow.";
        viewport.LongDescription = "Choose New route, Open pipe/duct/conduit end or Mid-run 90-degree branch, then use the same in-view preview and controls. " +
            "Use Snap finish · FAMILY CONNECTOR for a direct finish on an exact free matching family port. Click this command again to resume an active draft. Tab cycles XY/XZ/YZ; Tab+Q toggles a 45-degree lock in the same plane; Tab+Space cycles 45-degree planes. " +
            "Hold Space and middle-drag to pan; Space+Shift and middle-drag to orbit; Space+wheel to zoom. " +
            "Create commits accepted points immediately without another confirmation. Original pad commands remain available. " +
            "Pipe branches use the main Pipe Type’s Tee/Tap preference (tap = no main split); source taps can choose a smaller branch diameter. Round/rectangular ducts inherit profile/dimensions; conduits inherit type/level/diameter without a system type. Conduit tees are experimental and may be rejected by Revit/content. Nearby connection guides show dashed lines, target IDs and true 3D gaps; use the highlighted snap explicitly, or use native Snap finish to existing, to finish on a second run without restarting; true duct takeoffs have a separate action. No reducers, oval-duct connections or automatic proximity-based connection.";
        var labels = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.3DLabels", "3D\nLabels", typeof(App).Assembly.Location, typeof(RouteAnnotationCommand).FullName!));
        RibbonImages.Apply(labels, RibbonIcon.Labels);
        labels.ToolTip = "Add/remove saved element-linked measurements on straight pipes, ducts and conduits, or show/hide them.";
        labels.LongDescription = "Custom screen-facing labels in orthographic 3D views. A solid nearby dimension line and length-only text follow their owning elements, without a leader. Not native Revit dimensions/tags, and not a sheet/export workflow. Select elements normally, then Enter in the Apply labels panel to register without a native Finish step. Use 3D Labels → Dimension text color or the routing panel’s swatched dropdown to choose a session-wide font color for live and saved measurements; solid line colors stay unchanged. During 3D Routing use Live dimensions and Keep labels after Create.";
        var labelsToggle = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.Toggle3DLabels", "Labels\nON", typeof(App).Assembly.Location, typeof(ToggleRouteLabelsCommand).FullName!));
        RibbonImages.Apply(labelsToggle, RibbonIcon.LabelsOn);
        labelsToggle.LongDescription = "Turns all SmoothRoute 3D labels on/off for this Revit session, including live routing measurements and saved labels. No elements or saved label memberships are deleted. The routing panel has the same Show 3D labels switch. Keep labels after Create controls saving, not visibility.";
        var systemFamilies = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.SystemFamilies", "System\nFamilies", typeof(App).Assembly.Location, typeof(SystemFamilyCommand).FullName!));
        RibbonImages.Apply(systemFamilies, RibbonIcon.SystemFamilies);
        systemFamilies.ToolTip = "Filter Family + System Type + Size across the project, count matches, then highlight or temporarily isolate in 3D.";
        systemFamilies.LongDescription = "Open an orthographic 3D view, choose a native piping/HVAC System Type, then filter by Family + Size and check type/size rows. Type filtering includes separate systems and disconnected native assignments, not just one connected network. Connected-system-only picking remains an explicit alternative. Highlight uses native selection; isolation is temporary and resettable. No Mark edits, renumbering or permanent graphics overrides. Linked models, electrical circuits and conduit networks are not included.";
        var bomTrim = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.FloorBomTrim", "Split With\nGap", typeof(App).Assembly.Location, typeof(BomTrimCommand).FullName!));
        RibbonImages.Apply(bomTrim, RibbonIcon.BomTrim);
        bomTrim.ToolTip = "Draw a finite horizontal line across visible straight pipes, ducts and conduits. Second click splits with a 1 mm gap; both pieces stay.";
        bomTrim.LongDescription = "Use a project copy. Open a vertical elevation/section, pick the cutting line's start with native snaps, extend the live red horizontal segment, then click its end to cut. Only active-view visible straight native pipe/duct/conduit centerlines crossing that finite segment qualify. Hidden, cropped, beyond-depth and out-of-span crossings stay untouched. Both pieces remain with a centered 1 mm along-run gap and open inner ends; original outer connections and fittings/accessories must stay. No floor-side deletion, whole-project plane, review dialog, cap or recoloring. Unsafe runs roll back individually and report skips. Successful cuts return directly to the model with both pieces selected; one Undo reverses the stroke.";
        RouteAnnotationDisplay.Start(application, labelsToggle);
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        try { ViewportRouteSession.Current?.StopInApi(false); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError("SmoothRoute shutdown: " + ex); }
        try { LabelSelectionSession.Current?.StopInApi(); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError("SmoothRoute label selection shutdown: " + ex); }
        RouteAnnotationDisplay.Stop();
        return Result.Succeeded;
    }
}
