using System.Text;
using System.Text.Json;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using LabGateway.Fhir;
using LabGateway.Hl7;
using LabGateway.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MongoDB.Bson;
using MongoDB.Driver;
using Testcontainers.MongoDb;
using Task = System.Threading.Tasks.Task;

namespace LabGateway.Tests;

/// <summary>Skips the Mongo tests where no MongoDB can be had, unless REQUIRE_MONGO_TESTS=1.</summary>
public sealed class MongoFactAttribute : FactAttribute
{
    public MongoFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("REQUIRE_MONGO_TESTS") == "1") return;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MONGO_TEST_URL"))) return;
        if (!HasDocker())
            Skip = "No MongoDB: set MONGO_TEST_URL or run Docker (Testcontainers); REQUIRE_MONGO_TESTS=1 fails instead of skipping.";
    }

    private static bool HasDocker()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOCKER_HOST"))) return true;
        if (File.Exists("/var/run/docker.sock")) return true;
        if (OperatingSystem.IsWindows())
        {
            try { return Directory.GetFiles(@"\\.\pipe\").Any(p => p.Contains("docker_engine")); }
            catch (IOException) { return false; }
        }
        return false;
    }
}

public sealed class MongoFixture : IAsyncLifetime
{
    private MongoDbContainer? _container;
    public string Url { get; private set; } = "";
    public IMongoClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var env = Environment.GetEnvironmentVariable("MONGO_TEST_URL");
        if (!string.IsNullOrEmpty(env)) Url = env;
        else if (new MongoFactAttribute().Skip is null)
        {
            _container = new MongoDbBuilder().WithImage("mongo:7.0").Build();
            await _container.StartAsync();
            Url = _container.GetConnectionString();
        }
        if (Url.Length > 0) Client = new MongoClient(Url);
    }

    public async Task DisposeAsync()
    {
        if (_container is not null) await _container.DisposeAsync();
    }

    public static string NewDatabaseName() => "t" + Guid.NewGuid().ToString("N");
}

public class MongoStoreTests(MongoFixture mongo) : IClassFixture<MongoFixture>
{
    private static readonly JsonSerializerOptions FhirJson = new JsonSerializerOptions().ForFhir(ModelInfo.ModelInspector);

    private static Bundle Mapped() => new OruToFhirMapper().Map(Hl7Message.Parse(ParserTests.Sample()));

    private static string Json(Resource r) => JsonSerializer.Serialize(r, FhirJson);

    private static Bundle Observations(params (string Id, string Patient, decimal Value)[] obs)
    {
        var b = new Bundle { Type = Bundle.BundleType.Collection };
        foreach (var (id, patient, value) in obs)
            b.Entry.Add(new Bundle.EntryComponent
            {
                Resource = new Observation
                {
                    Id = id,
                    Status = ObservationStatus.Final,
                    Code = new CodeableConcept { Text = "test" },
                    Subject = new ResourceReference($"Patient/{patient}"),
                    Value = new Quantity(value, "mg/dL"),
                },
            });
        return b;
    }

    private static Bundle Observations(params (string Id, string Patient)[] obs) =>
        Observations(obs.Select(o => (o.Id, o.Patient, 1.0m)).ToArray());

    private IMongoDatabase NewDb() => mongo.Client.GetDatabase(MongoFixture.NewDatabaseName());

    [MongoFact]
    public void Mongo_round_trip()
    {
        var store = new MongoResultStore(NewDb());
        var bundle = Mapped();
        store.Save(bundle);

        var original = bundle.Entry.Select(e => e.Resource).OfType<Observation>().First();
        var got = store.Get("Observation", original.Id);
        Assert.NotNull(got);
        Assert.Equal(Json(original), Json(got!));
        Assert.Null(store.Get("Observation", "missing"));
    }

    [MongoFact]
    public void Mongo_list_filters_by_subject_in_id_order()
    {
        var store = new MongoResultStore(NewDb());
        store.Save(Observations(("o-c", "p1"), ("o-a", "p1"), ("o-b", "p2"), ("o-d", "p1")));

        Assert.Equal(["o-a", "o-c", "o-d"], store.List("Observation", "Patient/p1").Select(r => r.Id));
        Assert.Equal(4, store.List("Observation").Count);
    }

    [MongoFact]
    public void Mongo_save_is_an_upsert()
    {
        var db = NewDb();
        var store = new MongoResultStore(db);
        store.Save(Observations(("o-1", "p1", 5.0m)));
        var second = Observations(("o-1", "p1", 7.5m));
        store.Save(second);

        Assert.Equal(1, db.GetCollection<BsonDocument>("resources").CountDocuments(new BsonDocument("type", "Observation")));
        Assert.Equal(Json(second.Entry[0].Resource), Json(store.Get("Observation", "o-1")!));
    }

    [MongoFact]
    public void Mongo_data_survives_a_new_store_instance()
    {
        var db = NewDb();
        new MongoResultStore(db).Save(Observations(("o-1", "p1"), ("o-2", "p1")));

        var again = new MongoResultStore(db);
        Assert.Equal(["o-1", "o-2"], again.List("Observation", "Patient/p1").Select(r => r.Id));
        Assert.NotNull(again.Get("Observation", "o-1"));
    }

    [MongoFact]
    public async Task Mongo_raw_message_kept_verbatim()
    {
        var db = NewDb();
        const string text = "MSH|^~\\&|A|B\rPID|1\r";
        await new MongoRawMessageStore(db).SaveAsync(text, CancellationToken.None);

        var doc = Assert.Single(await db.GetCollection<BsonDocument>("raw_messages").Find(new BsonDocument()).ToListAsync());
        Assert.Equal(text, doc["er7"].AsString);
        Assert.InRange((DateTime.UtcNow - doc["receivedAt"].ToUniversalTime()).TotalSeconds, -60, 60);
    }

    private static WebApplicationFactory<Program> Host(string database, string? url) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Storage:Backend", "mongodb");
            if (url is not null) b.UseSetting("Storage:MongoUrl", url);
            b.UseSetting("Storage:MongoDatabase", database);
        });

    [MongoFact]
    public async Task Api_backend_mongodb_stores_and_serves()
    {
        var name = MongoFixture.NewDatabaseName();
        using var factory = Host(name, mongo.Url);
        var client = factory.CreateClient();

        var post = await client.PostAsync("/hl7/oru",
            new StringContent(ParserTests.Sample(), Encoding.UTF8, "x-application/hl7-v2+er7"));
        post.EnsureSuccessStatusCode();
        using var posted = JsonDocument.Parse(await post.Content.ReadAsStringAsync());
        var observations = posted.RootElement.GetProperty("entry").EnumerateArray()
            .Count(e => e.GetProperty("resource").GetProperty("resourceType").GetString() == "Observation");
        Assert.True(observations > 0);

        using var search = JsonDocument.Parse(await client.GetStringAsync("/fhir/Observation?patient=pat-SYNTHMRN-SYN000123"));
        Assert.Equal(observations, search.RootElement.GetProperty("total").GetInt32());

        var db = mongo.Client.GetDatabase(name);
        Assert.Equal(observations, db.GetCollection<BsonDocument>("resources").CountDocuments(new BsonDocument("type", "Observation")));
        var raw = Assert.Single(await db.GetCollection<BsonDocument>("raw_messages").Find(new BsonDocument()).ToListAsync());
        Assert.Equal(ParserTests.Sample(), raw["er7"].AsString);
    }

    [MongoFact]
    public async Task Api_rejected_message_still_kept_raw_in_mongo()
    {
        var name = MongoFixture.NewDatabaseName();
        using var factory = Host(name, mongo.Url);
        var bad = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|C1|P|2.5.1\rPID|1||\r";

        var res = await factory.CreateClient().PostAsync("/hl7/oru",
            new StringContent(bad, Encoding.UTF8, "x-application/hl7-v2+er7"));

        Assert.Equal((System.Net.HttpStatusCode)422, res.StatusCode);
        var raw = Assert.Single(await mongo.Client.GetDatabase(name)
            .GetCollection<BsonDocument>("raw_messages").Find(new BsonDocument()).ToListAsync());
        Assert.Equal(bad, raw["er7"].AsString);
    }

    [Fact]
    public void Mongo_backend_without_url_throws()
    {
        using var factory = Host("unused", url: null);
        var ex = Record.Exception(() => factory.CreateClient());

        Exception? e = ex;
        while (e is not null && !(e is InvalidOperationException && e.Message.Contains("Storage:MongoUrl")))
            e = e.InnerException;
        Assert.NotNull(e);
    }
}
