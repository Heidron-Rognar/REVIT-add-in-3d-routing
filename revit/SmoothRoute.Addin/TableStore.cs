using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace SmoothRoute;

// The native element is the persistent owner of a table. No external sidecar file
// is needed, and saving/reopening the RVT retains the cell data and representation.
internal static class TableStore
{
    internal static readonly Guid SchemaId = new("6f7d2f4a-5c51-4f4f-9f5f-3e6f0a2f8e17");
    private const int MaximumPayloadCharacters = 12_000_000;

    private static Schema? ExistingSchema => Schema.Lookup(SchemaId);

    private static Schema GetOrCreateSchema()
    {
        if (ExistingSchema is { } existing) return existing;
        var builder = new SchemaBuilder(SchemaId);
        builder.SetSchemaName("SmoothRoute.Tables");
        builder.SetDocumentation("Saved SmoothRoute table contents and native representation metadata.");
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.AddSimpleField("Version", typeof(int));
        builder.AddSimpleField("Id", typeof(string));
        builder.AddSimpleField("Payload", typeof(string));
        return builder.Finish();
    }

    public static void Write(Element element, TableRecord record)
    {
        if (element is null) throw new ArgumentNullException(nameof(element));
        if (record is null) throw new ArgumentNullException(nameof(record));
        if (!element.Document.IsModifiable)
            throw new InvalidOperationException("Table data must be written inside the table's transaction.");
        var payload = TableSerialization.Serialize(record);
        if (payload.Length > MaximumPayloadCharacters)
            throw new InvalidOperationException("The table text is too large for Revit extensible storage. Shorten a cell or reduce the table size.");
        var schema = GetOrCreateSchema();
        var entity = new Entity(schema);
        entity.Set(schema.GetField("Version"), record.Version);
        entity.Set(schema.GetField("Id"), record.Id);
        entity.Set(schema.GetField("Payload"), payload);
        element.SetEntity(entity);
    }

    public static TableRecord? Read(Element? element)
    {
        if (element is null || ExistingSchema is not { } schema) return null;
        var entity = element.GetEntity(schema);
        if (!entity.IsValid()) return null;
        var payload = entity.Get<string>(schema.GetField("Payload"));
        if (string.IsNullOrWhiteSpace(payload)) return null;
        return TableSerialization.Deserialize(payload);
    }

    // A detail group is the draggable owner for 2D/sheet tables. Clicking a member
    // resolves to that group; model tables use their DirectShape directly.
    public static Element? ResolveController(Document document, Element? selected)
    {
        if (document is null || selected is null) return null;
        if (Read(selected) is not null) return selected;
        if (selected.GroupId != ElementId.InvalidElementId &&
            document.GetElement(selected.GroupId) is { } group && Read(group) is not null) return group;
        return null;
    }
}
