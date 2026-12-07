using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace SmoothRoute;

// Reads model snapshots only from Revit API events. The renderer follows the live camera
// by itself; no WPF timer, modeless model access or persistent model-text geometry is used.
internal static class RouteAnnotationDisplay
{
    private static UIControlledApplication? _application;
    private static Document? _document;
    private static ElementId? _viewId;
    private static RoutePreviewServer? _server;
    private static PushButton? _toggleButton;
    private static bool _dirty = true;
    private static long _retryAfter;
    public static bool Visible { get; private set; } = true;
    public static AnnotationTextColor TextColor { get; private set; } = AnnotationTextColor.Default;
    public static string? LastError { get; private set; }
    public static void Start(UIControlledApplication application, PushButton toggleButton)
    {
        _application=application;
        _toggleButton=toggleButton; UpdateToggleButton();
        application.Idling+=Idle; application.ViewActivated+=ViewActivated;
        application.ControlledApplication.DocumentChanged+=Changed;
        application.ControlledApplication.DocumentClosing+=Closing;
    }
    // Explicit display-only API action, shared by the ribbon and routing checkbox.
    // Never touch saved membership or reset this preference when a route is created.
    public static void SetVisible(bool value, UIApplication application)
    {
        Visible=value; _dirty=true; _retryAfter=0;
        UpdateToggleButton();
        if(!value)Release();
        ViewportRouteSession.Current?.LabelsDisplayChangedInApi();
        application.ActiveUIDocument?.RefreshActiveView();
    }
    public static void SetTextColor(AnnotationTextColor color, UIApplication application)
    {
        _ = AnnotationColors.Resolve(color); // Reject invalid values before changing display state.
        TextColor = color; _dirty = true; _retryAfter = 0;
        ViewportRouteSession.Current?.LabelsDisplayChangedInApi();
        application.ActiveUIDocument?.RefreshActiveView();
    }
    private static void UpdateToggleButton()
    {
        if(_toggleButton is null)return;
        RibbonImages.Apply(_toggleButton, Visible ? RibbonIcon.LabelsOn : RibbonIcon.LabelsOff);
        _toggleButton.ItemText=Visible?"Labels\nON":"Labels\nOFF";
        _toggleButton.ToolTip=Visible?"3D labels are ON. Click to hide all live and saved labels without deleting them.":
            "3D labels are OFF. Click to show saved labels and any enabled live routing measurements.";
    }
    public static void Invalidate(){_dirty=true;}
    private static void ViewActivated(object? sender,ViewActivatedEventArgs e){_dirty=true;}
    private static void Changed(object? sender,DocumentChangedEventArgs e)
    {if(_document is null || e.GetDocument().Equals(_document))_dirty=true;}
    private static void Closing(object? sender,DocumentClosingEventArgs e)
    {if(_document is not null && e.Document.Equals(_document))Release();}
    private static void Idle(object? sender,IdlingEventArgs e)
    {
        if(sender is not UIApplication application || Environment.TickCount64 < _retryAfter)return;
        try
        {
            var ui=application.ActiveUIDocument;
            if(!Visible || ui is null || ui.Document.IsFamilyDocument ||
                ui.ActiveView is not View3D { IsPerspective:false,IsTemplate:false } || ViewportRouteSession.Current is not null)
            {
                var hadServer=_server is not null;Release();
                if(hadServer && ui is not null)ui.RefreshActiveView();
                return;
            }
            if(ui.Document.IsModifiable)return;
            if(_document is null || !_document.Equals(ui.Document) || _viewId!=ui.ActiveView.Id)
            {
                Release();_document=ui.Document;_viewId=ui.ActiveView.Id;_dirty=true;
            }
            if(_server?.RenderError is { } renderError)throw new InvalidOperationException("3D label renderer: "+renderError);
            if(!_dirty)return;
            _dirty=false;
            var labels=RouteAnnotationStore.Read(ui.Document,ui.ActiveView.Id);
            if(labels.Count==0)
            {
                if(_server is not null){_server.Dispose();_server=null;ui.RefreshActiveView();}
                return;
            }
            if(_server is null){_server=new RoutePreviewServer(ui.Document,ui.ActiveView.Id);_server.Register();}
            _server.Update(Array.Empty<PreviewLine>(),labels);LastError=null;
            ui.RefreshActiveView();
        }
        catch(Exception ex){LastError=ex.Message;System.Diagnostics.Trace.TraceError("SmoothRoute saved 3D labels: "+ex);Release();_retryAfter=Environment.TickCount64+5000;}
    }
    private static void Release()
    {
        try{_server?.Dispose();}catch(Exception ex){System.Diagnostics.Trace.TraceError("SmoothRoute 3D label cleanup: "+ex.Message);}
        _server=null;_document=null;_viewId=null;_dirty=true;
    }
    public static void Stop()
    {
        if(_application is not null)
        {
            _application.Idling-=Idle;_application.ViewActivated-=ViewActivated;
            _application.ControlledApplication.DocumentChanged-=Changed;
            _application.ControlledApplication.DocumentClosing-=Closing;
            _application=null;
            _toggleButton=null;
        }
        Release();
    }
}
