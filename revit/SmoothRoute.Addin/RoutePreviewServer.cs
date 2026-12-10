using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;

namespace SmoothRoute;

// Only temporary graphics: never a DirectShape, model curve, family, or document transaction.
internal sealed class RoutePreviewServer : IDirectContext3DServer, IDisposable
{
    private readonly Guid _id = Guid.NewGuid();
    private readonly Document _document;
    private readonly ElementId _viewId;
    private readonly object _gate = new();
    private PreviewLine[] _lines = Array.Empty<PreviewLine>();
    private AnnotationMeasure[] _annotations = Array.Empty<AnnotationMeasure>();
    private PreviewLine[] _renderLines = Array.Empty<PreviewLine>();
    private AnnotationCamera? _builtCamera;
    private int _version;
    private AnnotationTextColor _textColor;
    private int _builtVersion = -1;
    private VertexBuffer? _vertices;
    private IndexBuffer? _indices;
    private VertexFormat? _format;
    private EffectInstance? _effect;
    private bool _disposed;
    private bool _registered;
    private string? _renderError;
    public string? RenderError { get { lock (_gate) return _renderError; } }

    public RoutePreviewServer(Document document, ElementId viewId) { _document = document; _viewId = viewId; }
    public Guid GetServerId() => _id;
    public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;
    public string GetName() => "SmoothRoute 3D graphics";
    public string GetDescription() => "Temporary route graphics and element-linked measurement display, scoped to one document and orthographic 3D view.";
    public string GetVendorId() => "SMRT";
    public string GetApplicationId() => "";
    public string GetSourceId() => "";
    public bool UsesHandles() => false;
    // Always drawn in the transparent pass: the guide grid, anchor cross and route preview must not
    // be hidden behind walls, ducts or the floor slab. Without this, a route drawn on the far side of
    // any model geometry simply disappears in a flat ViewCube view where the camera is level with
    // the slab. Nothing here is a model element, so showing it through geometry cannot mislead about
    // what has been created.
    public bool UseInTransparentPass(View view) => true;
    public bool CanExecute(View view) => !_disposed && _document.IsValidObject && view.Document.Equals(_document) && view.Id == _viewId && view is View3D { IsPerspective: false };

    public void Register()
    {
        var service = ExternalServiceRegistry.GetService(GetServiceId()) as MultiServerService
            ?? throw new InvalidOperationException("Revit's DirectContext3D service is unavailable.");
        service.AddServer(this); _registered = true;
        try
        {
            var active = service.GetActiveServerIds().ToList(); active.Add(_id); service.SetActiveServers(active);
        }
        catch { service.RemoveServer(_id); _registered = false; throw; }
    }

    public void Update(IReadOnlyList<PreviewLine> lines, IReadOnlyList<AnnotationMeasure>? annotations = null)
    {
        lock (_gate)
        {
            _lines = lines.ToArray(); _annotations = annotations?.ToArray() ?? Array.Empty<AnnotationMeasure>();
            // Capture the preference in the API update, not in a render callback.
            _textColor = RouteAnnotationDisplay.TextColor; _version++;
        }
    }

    public Outline GetBoundingBox(View view)
    {
        lock (_gate)
        {
            var points = _lines.SelectMany(line => new[] { line.A, line.B })
                .Concat(_annotations.SelectMany(a => new[] { a.Start, a.End })).ToList();
            if (points.Count == 0) return new Outline(new XYZ(-1, -1, -1), new XYZ(1, 1, 1));
            return new Outline(new XYZ(points.Min(p => p.X) / 304.8 - 0.01, points.Min(p => p.Y) / 304.8 - 0.01, points.Min(p => p.Z) / 304.8 - 0.01),
                new XYZ(points.Max(p => p.X) / 304.8 + 0.01, points.Max(p => p.Y) / 304.8 + 0.01, points.Max(p => p.Z) / 304.8 + 0.01));
        }
    }

    public void RenderScene(View view, DisplayStyle displayStyle)
    {
        lock (_gate)
        {
            if (_disposed || (_lines.Length == 0 && _annotations.Length == 0)) return;
            try
            {
                AnnotationCamera? frame = null;
                if (_annotations.Length > 0)
                {
                    // Camera-only rendering API: never read model elements/UIView or change the
                    // document here. This frame follows orbit redraws without waiting for Idling.
                    var camera = DrawContext.GetCamera(); var rectangle = DrawContext.GetViewRectangle();
                    var width = Math.Abs(rectangle.Right - rectangle.Left);
                    if (width <= 0 || camera.HorizontalExtent <= 0) return;
                    var up = camera.UpDirection.Normalize();
                    var right = camera.ViewDirection.CrossProduct(up).Normalize();
                    frame = new AnnotationCamera(Mm(camera.EyePosition), Direction(right), Direction(up),
                        camera.HorizontalExtent * 304.8, camera.VerticalExtent * 304.8,
                        camera.HorizontalOffset * 304.8, camera.VerticalOffset * 304.8, camera.HorizontalExtent * 304.8 / width);
                }
                if (_builtVersion != _version || _builtCamera != frame || _vertices is null || !_vertices.IsValid() || _indices is null || !_indices.IsValid() ||
                    _format is null || !_format.IsValid() || _effect is null || !_effect.IsValid())
                {
                    _renderLines = frame is { } cameraFrame ? _lines.Concat(AnnotationGeometry.Build(_annotations, cameraFrame)).ToArray() : _lines;
                    _builtCamera = frame;
                    if (_renderLines.Length == 0) { ReleaseBuffers(); _builtVersion = _version; return; }
                    if (_renderLines.Length > 16000) throw new InvalidOperationException("The preview exceeds its bounded line-buffer budget.");
                    BuildBuffers();
                }
                DrawContext.FlushBuffer(_vertices!, _renderLines.Length * 2, _indices!, _renderLines.Length * IndexLine.GetSizeInShortInts(),
                    _format!, _effect!, PrimitiveType.LineList, 0, _renderLines.Length);
            }
            catch (Exception ex)
            {
                // Never display dialogs or mutate Revit from a rendering callback.
                _renderError = ex.Message;
            }
        }
    }

    private ColorWithTransparency ColorFor(PreviewInk ink)
    {
        if (ink is PreviewInk.DimensionText or PreviewInk.DimensionDraftText)
        {
            var rgb = AnnotationColors.Resolve(_textColor, ink == PreviewInk.DimensionDraftText);
            return new(rgb.R, rgb.G, rgb.B, 0);
        }
        return ink switch
        {
            PreviewInk.Dimension => new(230, 240, 255, 0), PreviewInk.DimensionDraft => new(255, 219, 135, 0),
            PreviewInk.Nearby => new(105, 245, 155, 0), PreviewInk.NearbyBlocked => new(255, 168, 72, 0),
            PreviewInk.Route => new(54, 225, 190, 0), PreviewInk.Candidate => new(255, 208, 88, 0),
            PreviewInk.Warning => new(255, 130, 74, 0), PreviewInk.Invalid => new(255, 76, 76, 0),
            PreviewInk.AxisU => new(126, 180, 255, 0),
            PreviewInk.AxisV => new(184, 152, 255, 0),
            // Bulletproof anchor marker: bright white and drawn through model geometry, so the
            // route start is visible even when the plane is edge-on or the model surrounds it.
            PreviewInk.Anchor => new(255, 255, 255, 0), _ => new(74, 116, 164, 0)
        };
    }
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint Direction(XYZ p) => new(p.X, p.Y, p.Z);
    private static XYZ Xyz(RoutePoint p) => new(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);

    private void BuildBuffers()
    {
        ReleaseBuffers();
        var vertexFloats = _renderLines.Length * 2 * VertexPositionColored.GetSizeInFloats();
        _vertices = new VertexBuffer(vertexFloats); _vertices.Map(vertexFloats);
        try
        {
            var stream = _vertices.GetVertexStreamPositionColored();
            foreach (var line in _renderLines)
            {
                var color = ColorFor(line.Ink);
                stream.AddVertex(new VertexPositionColored(Xyz(line.A), color));
                stream.AddVertex(new VertexPositionColored(Xyz(line.B), color));
            }
        }
        finally { _vertices.Unmap(); }
        var indexCount = _renderLines.Length * IndexLine.GetSizeInShortInts();
        _indices = new IndexBuffer(indexCount); _indices.Map(indexCount);
        try
        {
            var stream = _indices.GetIndexStreamLine();
            for (var i = 0; i < _renderLines.Length; i++) stream.AddLine(new IndexLine(i * 2, i * 2 + 1));
        }
        finally { _indices.Unmap(); }
        _format = new VertexFormat(VertexFormatBits.PositionColored);
        _effect = new EffectInstance(VertexFormatBits.PositionColored);
        _builtVersion = _version;
    }

    private void ReleaseBuffers()
    {
        _vertices?.Dispose(); _indices?.Dispose(); _format?.Dispose(); _effect?.Dispose();
        _vertices = null; _indices = null; _format = null; _effect = null;
    }
    public void Dispose()
    {
        // Called only in a valid Revit API context (command, external event, close/shutdown event).
        lock (_gate) { _disposed = true; _lines = Array.Empty<PreviewLine>(); _annotations = Array.Empty<AnnotationMeasure>(); _renderLines = Array.Empty<PreviewLine>(); ReleaseBuffers(); }
        if (_registered)
        {
            try
            {
                var service = ExternalServiceRegistry.GetService(GetServiceId()) as MultiServerService;
                if (service is not null)
                {
                    try { service.SetActiveServers(service.GetActiveServerIds().Where(id => id != _id).ToList()); }
                    finally { service.RemoveServer(_id); }
                }
            }
            finally { _registered = false; }
        }
    }
}
