using System.Text.Json;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using MongoDB.Bson;
using MongoDB.Driver;
using Task = System.Threading.Tasks.Task;

namespace LabGateway.Storage;

/// <summary>
/// Keeps FHIR resources in one MongoDB collection, one document per resource:
/// _id "Type/id", type, id, subject (when the resource has one) and the
/// resource as a FHIR JSON string, so decimals round-trip as written.
/// </summary>
public sealed class MongoResultStore : IResultStore
{
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions().ForFhir(ModelInfo.ModelInspector);
    private readonly IMongoCollection<BsonDocument> _resources;

    public MongoResultStore(IMongoDatabase db)
    {
        _resources = db.GetCollection<BsonDocument>("resources");
        _resources.Indexes.CreateOne(new CreateIndexModel<BsonDocument>(
            Builders<BsonDocument>.IndexKeys.Ascending("type").Ascending("subject").Ascending("id")));
    }

    public void Save(Bundle bundle)
    {
        foreach (var entry in bundle.Entry)
        {
            if (entry.Resource is not { Id: not null } r) continue;
            var key = $"{r.TypeName}/{r.Id}";
            var doc = new BsonDocument { ["_id"] = key, ["type"] = r.TypeName, ["id"] = r.Id };
            if (ResultSubject.Of(r) is { } subject) doc["subject"] = subject;
            doc["json"] = JsonSerializer.Serialize(r, Json);
            _resources.ReplaceOne(Builders<BsonDocument>.Filter.Eq("_id", key), doc, new ReplaceOptions { IsUpsert = true });
        }
    }

    public Resource? Get(string type, string id)
    {
        var doc = _resources.Find(Builders<BsonDocument>.Filter.Eq("_id", $"{type}/{id}")).FirstOrDefault();
        return doc is null ? null : Parse(doc);
    }

    public IReadOnlyList<Resource> List(string type, string? subjectReference = null)
    {
        var f = Builders<BsonDocument>.Filter;
        var filter = f.Eq("type", type);
        if (subjectReference is not null) filter &= f.Eq("subject", subjectReference);
        return _resources.Find(filter).Sort(Builders<BsonDocument>.Sort.Ascending("id")).ToList()
            .Select(Parse).ToList();
    }

    private static Resource Parse(BsonDocument doc) =>
        JsonSerializer.Deserialize<Resource>(doc["json"].AsString, Json)!;
}

/// <summary>Keeps the raw HL7 text of each message in collection raw_messages, with its arrival time.</summary>
public sealed class MongoRawMessageStore(IMongoDatabase db) : IRawMessageStore
{
    private readonly IMongoCollection<BsonDocument> _raw = db.GetCollection<BsonDocument>("raw_messages");

    public Task SaveAsync(string er7, CancellationToken ct) =>
        _raw.InsertOneAsync(new BsonDocument { ["receivedAt"] = DateTime.UtcNow, ["er7"] = er7 }, cancellationToken: ct);
}
