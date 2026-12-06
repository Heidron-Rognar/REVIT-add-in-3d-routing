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
    private int _version;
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
    public string GetName() => "SmoothRoute viewport draft";
    public string GetDescription() => "Temporary pipe wireframe and routing plane, scoped to one document and 3D view.";
    public string GetVendorId() => "SMRT";
    public string GetApplicationId() => "";
    public string GetSourceId() => "";
    public bool UsesHandles() => false;
    public bool UseInTransparentPass(View view) => false;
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

    public void Update(IReadOnlyList<PreviewLine> lines)
    {
        lock (_gate) { _lines = lines.ToArray(); _version++; }
    }

    public Outline GetBoundingBox(View view)
    {
        lock (_gate)
        {
            var points = _lines.SelectMany(line => new[] { line.A, line.B }).ToList();
            if (points.Count == 0) return new Outline(new XYZ(-1, -1, -1), new XYZ(1, 1, 1));
            return new Outline(new XYZ(points.Min(p => p.X) / 304.8 - 0.01, points.Min(p => p.Y) / 304.8 - 0.01, points.Min(p => p.Z) / 304.8 - 0.01),
                new XYZ(points.Max(p => p.X) / 304.8 + 0.01, points.Max(p => p.Y) / 304.8 + 0.01, points.Max(p => p.Z) / 304.8 + 0.01));
        }
    }

    public void RenderScene(View view, DisplayStyle displayStyle)
    {
        lock (_gate)
        {
            if (_disposed || _lines.Length == 0) return;
            try
            {
                if (_builtVersion != _version || _vertices is null || !_vertices.IsValid() || _indices is null || !_indices.IsValid() ||
                    _format is null || !_format.IsValid() || _effect is null || !_effect.IsValid()) BuildBuffers();
                DrawContext.FlushBuffer(_vertices!, _lines.Length * 2, _indices!, _lines.Length * IndexLine.GetSizeInShortInts(),
                    _format!, _effect!, PrimitiveType.LineList, 0, _lines.Length);
            }
            catch (Exception ex)
            {
                // Never display dialogs or mutate Revit from a rendering callback.
                _renderError = ex.Message;
            }
        }
    }

    private static ColorWithTransparency ColorFor(PreviewInk ink) => ink switch
    {
        PreviewInk.Nearby => new(105, 245, 155, 0), PreviewInk.NearbyBlocked => new(255, 168, 72, 0),
        PreviewInk.Route => new(54, 225, 190, 0), PreviewInk.Candidate => new(255, 208, 88, 0),
        PreviewInk.Invalid => new(255, 96, 96, 0), PreviewInk.AxisU => new(126, 180, 255, 0),
        PreviewInk.AxisV => new(184, 152, 255, 0), _ => new(74, 116, 164, 0)
    };
    private static XYZ Xyz(RoutePoint p) => new(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);

    private void BuildBuffers()
    {
        ReleaseBuffers();
        var vertexFloats = _lines.Length * 2 * VertexPositionColored.GetSizeInFloats();
        _vertices = new VertexBuffer(vertexFloats); _vertices.Map(vertexFloats);
        try
        {
            var stream = _vertices.GetVertexStreamPositionColored();
            foreach (var line in _lines)
            {
                var color = ColorFor(line.Ink);
                stream.AddVertex(new VertexPositionColored(Xyz(line.A), color));
                stream.AddVertex(new VertexPositionColored(Xyz(line.B), color));
            }
        }
        finally { _vertices.Unmap(); }
        var indexCount = _lines.Length * IndexLine.GetSizeInShortInts();
        _indices = new IndexBuffer(indexCount); _indices.Map(indexCount);
        try
        {
            var stream = _indices.GetIndexStreamLine();
            for (var i = 0; i < _lines.Length; i++) stream.AddLine(new IndexLine(i * 2, i * 2 + 1));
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
        lock (_gate) { _disposed = true; _lines = Array.Empty<PreviewLine>(); ReleaseBuffers(); }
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
