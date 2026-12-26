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
            "Inherits the source type, system and diameter. A first segment that continues straight on lengthens that pipe itself (no fitting); a turn uses an elbow. " +
            "No mid-pipe tees, linked pipes, or connections to a second existing pipe.";
        // Main 3D Routing button = smart start with NO dialog: the next click in
        // the viewport decides end / branch / equipment. The split drop-down keeps
        // New route and the explicit end and branch overrides. The smart button
        // keeps the old command ID so existing shortcuts still work.
        var routingDescription = "Smart start needs no dialog: the next viewport pick decides the source. A free pipe end lengthens its run when the first segment continues straight on and uses an elbow when it turns (ducts/conduits connect by union/elbow or coupling); an interior pick on a straight run makes a branch whose first segment is a 45° wye/lateral or a 90° tee (pipe Tee/Tap preference; ducts/conduits stay 90°); an equipment family starts at its exact free connector with inherited category/system/size. " +
            "Use Snap finish · FAMILY CONNECTOR for a direct finish on an exact free matching family port. Assign it a keyboard shortcut in View \u2192 User Interface \u2192 Keyboard Shortcuts if you want one key string for it. Click this command again to resume an active draft. Tab cycles XY/XZ/YZ; Tab+Q toggles a 45-degree lock in the same plane; Tab+Space cycles 45-degree planes. " +
            "Hold Space and middle-drag to pan; Space+Shift and middle-drag to orbit; Space+wheel to zoom. Create commits accepted points immediately without another confirmation. Original pad commands remain available. " +
            "Pipe branches use the main Pipe Type’s Tee/Tap preference (tap = no main split); source taps can choose a smaller branch diameter. Round/rectangular ducts inherit profile/dimensions; conduits inherit type/level/diameter without a system type. Conduit tees are experimental and may be rejected by Revit/content. Nearby connection guides show dashed lines, target IDs and true 3D gaps; use the highlighted snap explicitly, or use native Snap finish to existing, to finish on a second run without restarting; true duct takeoffs have a separate action. Straight open-end size mismatches can suggest/insert a reducer/transition for pipes, ducts and conduits (straight approach required); reducing tees and turn+reducer cases remain manual. No oval-duct connections or automatic proximity-based connection.";
        try
        {
            var routing = (SplitButton)panel.AddItem(new SplitButtonData("SmoothRoute.ViewportRouting", "3D\nRouting"));
            var smart = routing.AddPushButton(new PushButtonData(
                "SmoothRoute.ViewportExtend", "3D\nRouting", typeof(App).Assembly.Location, typeof(ViewportRouteCommand).FullName!));
            RibbonImages.Apply(smart, RibbonIcon.Routing3D);
            smart.ToolTip = "3D Routing — no dialog: pick a pipe/duct/conduit end, a branch position, or an equipment connector. Esc starts a standalone New route (asked once, then remembered).";
            smart.LongDescription = routingDescription;
            var newRoute = routing.AddPushButton(new PushButtonData(
                "SmoothRoute.ViewportNewRoute", "New\nRoute", typeof(App).Assembly.Location, typeof(ViewportNewRouteCommand).FullName!));
            newRoute.ToolTip = "Start a standalone pipe, duct or conduit route. Choose type/system/level/size, then click the start point.";
            newRoute.LongDescription = "Standalone viewport route with no existing connection. Opens the route properties window once. This entry is always available; pressing Esc at the main 3D Routing pick offers the same start, so the arrow is not required.";
            var openEnd = routing.AddPushButton(new PushButtonData(
                "SmoothRoute.ViewportOpenEnd", "Open\nEnd", typeof(App).Assembly.Location, typeof(ViewportOpenEndCommand).FullName!));
            openEnd.ToolTip = "Force open-end mode: pick a straight run near the free end to extend.";
            openEnd.LongDescription = "Explicit open-end override for when automatic detection should not decide. A straight first segment lengthens the pipe itself (no fitting); a turn uses an elbow. Ducts and conduits still join with a union/elbow or coupling. No occupied fitting replacement.";
            var branch = routing.AddPushButton(new PushButtonData(
                "SmoothRoute.ViewportBranch", "Branch\n45/90°", typeof(App).Assembly.Location, typeof(ViewportBranchCommand).FullName!));
            branch.ToolTip = "Force interior branch mode: pick an interior point on a straight run. Pipes accept a 45° wye/lateral or 90° tee first segment; ducts/conduits stay 90°.";
            branch.LongDescription = "Explicit branch override. The drawn first segment sets the angle: 45° wye/lateral or 90° tee for pipes (with the main Pipe Type’s Tee/Tap preference), 90° for ducts/conduits. The fitting angle is verified after Create; preserves existing connections or rolls back.";
            var suggest = routing.AddPushButton(new PushButtonData(
                "SmoothRoute.ViewportSuggest", "Suggest\nroute", typeof(App).Assembly.Location, typeof(ViewportSuggestCommand).FullName!));
            suggest.ToolTip = "Suggestion routing: pick two straight runs, then cycle generated routes ranked by elbow count, 45°/90° elbows and length.";
            suggest.LongDescription = "Picks two straight runs (an open end or an interior branch on either side) and proposes complete routes with the configured minimum leg. The best proposal opens in the normal viewport draft; Next suggestion cycles the alternatives. Nothing is created until Create, which still verifies every fitting and rolls back on failure.";
            RibbonImages.Apply(suggest, RibbonIcon.Routing3D);
            RibbonImages.Apply(routing, RibbonIcon.Routing3D);
            routing.ToolTip = "3D Routing — click for dialog-free smart start; Esc starts a standalone New route. The arrow also offers New route, Open end and Branch 45/90°.";
            routing.LongDescription = routingDescription;
        }
        catch (Exception ex)
        {
            // A split button must never block the add-in: fall back to the plain smart-start button.
            System.Diagnostics.Trace.TraceError("SmoothRoute split routing button: " + ex);
            try
            {
                var fallback = (PushButton)panel.AddItem(new PushButtonData(
                    "SmoothRoute.ViewportSmartStart", "3D\nRouting", typeof(App).Assembly.Location, typeof(ViewportRouteCommand).FullName!));
                RibbonImages.Apply(fallback, RibbonIcon.Routing3D);
                fallback.ToolTip = "3D Routing — no dialog: pick a pipe/duct/conduit end, a branch position, or an equipment connector.";
                fallback.LongDescription = routingDescription;
            }
            catch (Exception fallbackError) { System.Diagnostics.Trace.TraceError("SmoothRoute fallback routing button: " + fallbackError); }
        }
        var reroute = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.RerouteRun", "Reroute\nRun", typeof(App).Assembly.Location, typeof(RerouteRunCommand).FullName!));
        RibbonImages.Apply(reroute, RibbonIcon.Routing3D);
        reroute.ToolTip = "Reroute a straight pipe, duct or conduit run by redrawing its middle path in 3D.";
        reroute.LongDescription = "Pick one straight native pipe/duct/conduit. The two endpoints stay fixed; draw intermediate points in the 3D viewport and Create to replace the run in one transaction (Undo restores it). Original endpoint neighbors are reconnected when possible; failures roll back. Experimental — test in a disposable copy.";

        var labels = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.3DLabels", "3D\nLabels", typeof(App).Assembly.Location, typeof(RouteAnnotationCommand).FullName!));
        RibbonImages.Apply(labels, RibbonIcon.Labels);
        labels.ToolTip = "Add/remove saved element-linked measurements on straight pipes, ducts and conduits, or show/hide them.";
        labels.LongDescription = "Custom screen-facing labels in orthographic 3D views. A solid nearby dimension line and length-only text follow their owning elements, without a leader. Not native Revit dimensions/tags, and not a sheet/export workflow. Select elements normally, then Enter in the Apply labels panel to register without a native Finish step. Use 3D Labels → Dimension text color or the routing panel’s swatched dropdown to choose a session-wide font color for live and saved measurements; solid line colors stay unchanged. During 3D Routing use Live dimensions and Keep labels after Create.";
        var labelsToggle = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.Toggle3DLabels", "Labels\nON", typeof(App).Assembly.Location, typeof(ToggleRouteLabelsCommand).FullName!));
        RibbonImages.Apply(labelsToggle, RibbonIcon.LabelsOn);
        labelsToggle.LongDescription = "Turns all SmoothRoute 3D labels on/off for this Revit session, including live routing measurements and saved labels. No elements or saved label memberships are deleted. The routing panel has the same Show 3D labels switch. Keep labels after Create controls saving, not visibility.";
        var table = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.Table", "Table", typeof(App).Assembly.Location, typeof(TableCommand).FullName!));
        RibbonImages.Apply(table, RibbonIcon.Table);
        table.ToolTip = "Create, revise, or delete a draggable table in 3D, 2D, or on a sheet.";
        table.LongDescription = "Choose rows and columns, type arbitrary cell text, drag column borders, and apply left/center/right/justify plus top/center/bottom alignment. Orthographic 3D tables use saved wireframe geometry and vector text; 2D and sheet tables use native text notes and detail curves in a draggable detail group. Saved data is stored in the Revit project for reopen/edit revisions. Native plotting and host behavior require validation in Revit.";
        var autoDimension = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.AutoDimension", "Auto\nDimension", typeof(App).Assembly.Location, typeof(AutoDimensionCommand).FullName!));
        RibbonImages.Apply(autoDimension, RibbonIcon.AutoDimension);
        autoDimension.ToolTip = "Dimension duct/pipe centerlines to the nearest grids (X and Y) in plan views.";
        autoDimension.LongDescription = "Detects ducts, duct fittings, duct accessories, pipes, pipe fittings and pipe accessories visible in the target plan view(s) and places native dimensions from each element's centerline to the nearest grid — X to vertical grids, Y to horizontal grids. " +
            "Choose the dimension style name, font family and font size (mm) in the Auto Dimension window; they are saved as a project dimension type (an exact or numeric-suffixed type from the same naming scheme is reused only when its font and size already match). " +
            "Works in the active plan view or every plan view; one Undo removes all created dimensions and any new dimension type.";
        var systemFamilies = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.SystemFamilies", "System\nFamilies", typeof(App).Assembly.Location, typeof(SystemFamilyCommand).FullName!));
        RibbonImages.Apply(systemFamilies, RibbonIcon.SystemFamilies);
        systemFamilies.ToolTip = "Filter Family + System Type + Size across the project, count matches, then highlight or temporarily isolate in 3D.";
        systemFamilies.LongDescription = "Open an orthographic 3D view, choose a native piping/HVAC System Type, then filter by Family + Size and check type/size rows. Type filtering includes separate systems and disconnected native assignments, not just one connected network. Connected-system-only picking remains an explicit alternative. Highlight uses native selection; isolation is temporary and resettable. No Mark edits, renumbering or permanent graphics overrides. Linked models, electrical circuits and conduit networks are not included.";
        var bomTrim = (PushButton)panel.AddItem(new PushButtonData(
            "SmoothRoute.FloorBomTrim", "Split With\nGap", typeof(App).Assembly.Location, typeof(BomTrimCommand).FullName!));
        RibbonImages.Apply(bomTrim, RibbonIcon.BomTrim);
        bomTrim.ToolTip = "Draw a finite line in any direction across visible straight pipes, ducts and conduits. Click its endpoint to split crossings with a 1 mm gap; both pieces stay.";
        bomTrim.LongDescription = "Use a project copy. Open a vertical elevation/section, pick the cutting line's start with native snaps, draw the live red segment in any direction, then click its endpoint to cut. Only active-view visible straight native pipe/duct/conduit centerlines with a unique 2D projected intersection inside the finite segment qualify—including horizontal runs crossed by a vertical stroke. Hidden, cropped, beyond-depth and out-of-span crossings stay untouched. Both pieces remain with a centered 1 mm along-run gap and open inner ends; original outer connections and fittings/accessories must stay. No floor-side deletion, whole-project plane, review dialog, cap or recoloring. Unsafe runs roll back individually and report skips. Successful cuts return directly to the model with both pieces selected; one Undo reverses the stroke.";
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
