using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace SmoothRoute;

// The native element is the persistent owner of a table. No external sidecar file
// is needed, and saving/reopening the RVT retains the cell data and representation.
internal static class TableStore
{
    internal static readonly Guid SchemaId = new("6f7d2f4a-5c51-4f4f-9f5f-3e6f0a2f8e17");
    // Revit limits an extensible-storage string to 16 MB. Keep a safety margin
    // for UTF-8 text, whose JSON representation can expand for Unicode/control chars.
    private const int MaximumPayloadBytes = 12_000_000;

    private static Schema? ExistingSchema => Schema.Lookup(SchemaId);

    private static Schema GetOrCreateSchema()
    {
        if (ExistingSchema is { } existing) return existing;
        var builder = new SchemaBuilder(SchemaId);
        // Revit storage names must be C++ identifiers; periods are not accepted.
        builder.SetSchemaName("SmoothRouteTables");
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
        if (Encoding.UTF8.GetByteCount(payload) > MaximumPayloadBytes)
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
        try
        {
            var entity = element.GetEntity(schema);
            if (!entity.IsValid()) return null;
            var payloadField = schema.GetField("Payload");
            if (payloadField is null) return null;
            var payload = entity.Get<string>(payloadField);
            if (string.IsNullOrWhiteSpace(payload)) return null;
            return TableSerialization.Deserialize(payload);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // A damaged payload is not a table the editor can safely revise.
            return null;
        }
    }

    // A detail group is the draggable owner for 2D/sheet tables. Colored 3D tables
    // use a model group; unstyled 3D tables use their DirectShape directly. Clicking
    // a member resolves to the group that owns the saved table data.
    public static Element? ResolveController(Document document, Element? selected)
    {
        if (document is null || selected is null) return null;
        if (Read(selected) is not null) return selected;
        if (selected.GroupId != ElementId.InvalidElementId &&
            document.GetElement(selected.GroupId) is { } group && Read(group) is not null) return group;
        return null;
    }
}
