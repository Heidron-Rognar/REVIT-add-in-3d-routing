using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

// Persist only opt-in element membership, not text or coordinates. Values are read afresh
// from each owner, so moving/resizing it cannot leave an old saved measurement behind.
internal static class RouteAnnotationStore
{
    internal static readonly Guid SchemaId = new("1f9da780-0c7b-4c42-b6d9-4bd6107c31fb");
    public static bool Supported(Element e) => (e is Pipe or Duct or Conduit) && e.Location is LocationCurve { Curve: Line };
    public static bool IsMarked(Element e)
    {
        var schema = Schema.Lookup(SchemaId); if(schema is null)return false;
        var entity=e.GetEntity(schema);
        return entity.IsValid() && entity.Get<int>(schema.GetField("Version"))==1 && entity.Get<bool>(schema.GetField("Enabled"));
    }
    public static void Set(Element e, bool enabled)
    {
        if(!e.Document.IsModifiable)throw new InvalidOperationException("Annotation membership must be changed inside the explicit action's transaction.");
        if(!Supported(e))throw new ArgumentException("3D labels support native straight pipe, duct and conduit segments only.");
        var schema=Schema.Lookup(SchemaId);
        if(!enabled){if(schema is not null)e.DeleteEntity(schema);return;}
        if(schema is null)
        {
            var builder=new SchemaBuilder(SchemaId);
            builder.SetSchemaName("SmoothRoute3DLabels");
            builder.SetDocumentation("Opt-in custom 3D measurement display; values are derived from the owner element, not stored annotation text.");
            builder.SetReadAccessLevel(AccessLevel.Public); builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.AddSimpleField("Version",typeof(int)); builder.AddSimpleField("Enabled",typeof(bool));
            schema=builder.Finish();
        }
        var entity=new Entity(schema); entity.Set(schema.GetField("Version"),1);entity.Set(schema.GetField("Enabled"),true);
        e.SetEntity(entity);
    }
    public static AnnotationMeasure Measure(MEPCurve curve)
    {
        if(!Supported(curve))throw new ArgumentException("Choose a native straight MEP segment.");
        var line=(Line)((LocationCurve)curve.Location).Curve;
        var connector=curve.ConnectorManager.Connectors.Cast<Connector>().First(c=>c.ConnectorType==ConnectorType.End);
        var round=connector.Shape==ConnectorProfileType.Round;
        var diameter=curve is Pipe p?p.Diameter*304.8:curve is Conduit
            ?(curve.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.AsDouble()??0)*304.8
            :round?connector.Radius*2*304.8:0;
        var width=round?0:connector.Width*304.8;var height=round?0:connector.Height*304.8;
        var size=round?FormattableString.Invariant($"DIA {diameter:0.#} MM")
            :FormattableString.Invariant($"{(connector.Shape==ConnectorProfileType.Oval?"OVAL":"RECT")} {width:0.#} X {height:0.#} MM");
        var category=curve is Pipe?"PIPE":curve is Conduit?"CONDUIT":"DUCT";
        return new(Mm(line.GetEndPoint(0)),Mm(line.GetEndPoint(1)),(curve.ReferenceLevel?.ProjectElevation??0)*304.8,
            size,$"{category} #{curve.Id}",round?diameter/2:Math.Sqrt(width*width+height*height)/2);
    }
    public static IReadOnlyList<AnnotationMeasure> Read(Document document, ElementId viewId)
    {
        if(Schema.Lookup(SchemaId) is null)return Array.Empty<AnnotationMeasure>();
        using var filter=new ExtensibleStorageFilter(SchemaId);
        using var collector=new FilteredElementCollector(document,viewId);
        var result=new List<AnnotationMeasure>();
        foreach(var e in collector.WherePasses(filter).WhereElementIsNotElementType().Take(512))
        {
            try {if(e is MEPCurve curve && Supported(e) && IsMarked(e)) result.Add(Measure(curve));}
            catch(Exception){/* A deleted/unsupported owner is omitted; display never repairs the model. */}
        }
        return result;
    }
    private static RoutePoint Mm(XYZ p)=>new(p.X*304.8,p.Y*304.8,p.Z*304.8);
}
