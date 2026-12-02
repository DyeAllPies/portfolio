using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.S3;
using Amazon.S3.Model;
using Hl7.Fhir.Model;
using Task = System.Threading.Tasks.Task;
using Hl7.Fhir.Serialization;
using LabGateway.Fhir;
using LabGateway.Hl7;
using LabGateway.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LabGateway.Tests;

/// <summary>
/// Guards the DynamoDB and S3 code with fakes. A fake emulates the request shape
/// this code sends; it does not prove how the real services behave.
/// </summary>
public class AwsStoreTests
{
    private const string Table = "test-table";
    private const string Bucket = "test-bucket";
    private static readonly JsonSerializerOptions FhirJson = new JsonSerializerOptions().ForFhir(ModelInfo.ModelInspector);

    // Both fakes subclass the concrete client (the interfaces carry static abstract
    // members, which DispatchProxy cannot implement) and override only the calls used.
    private sealed class DynamoClient(FakeDynamo owner) : AmazonDynamoDBClient(
        new Amazon.Runtime.AnonymousAWSCredentials(), new AmazonDynamoDBConfig { RegionEndpoint = Amazon.RegionEndpoint.USEast1 })
    {
        public override Task<PutItemResponse> PutItemAsync(PutItemRequest request, CancellationToken ct = default) =>
            Task.FromResult(owner.Put(request));
        public override Task<GetItemResponse> GetItemAsync(GetItemRequest request, CancellationToken ct = default) =>
            Task.FromResult(owner.Get(request));
        public override Task<QueryResponse> QueryAsync(QueryRequest request, CancellationToken ct = default) =>
            Task.FromResult(owner.Query(request));
    }

    private sealed class S3Client(FakeS3 owner) : AmazonS3Client(
        new Amazon.Runtime.AnonymousAWSCredentials(), new AmazonS3Config { RegionEndpoint = Amazon.RegionEndpoint.USEast1 })
    {
        public override Task<PutObjectResponse> PutObjectAsync(PutObjectRequest request, CancellationToken ct = default)
        {
            owner.Puts.Add(request);
            return Task.FromResult(new PutObjectResponse());
        }
    }

    public sealed class FakeDynamo
    {
        private readonly SortedDictionary<(string Pk, string Sk), Dictionary<string, AttributeValue>> _items =
            new(Comparer<(string Pk, string Sk)>.Create((a, b) =>
            {
                var c = string.CompareOrdinal(a.Pk, b.Pk);
                return c != 0 ? c : string.CompareOrdinal(a.Sk, b.Sk);
            }));
        public int PageSize { get; init; } = 2;
        public List<object> Requests { get; } = [];
        public IReadOnlyCollection<Dictionary<string, AttributeValue>> Items => _items.Values;
        public IAmazonDynamoDB Client { get; }

        public FakeDynamo() => Client = new DynamoClient(this);

        internal PutItemResponse Put(PutItemRequest req)
        {
            Requests.Add(req);
            _items[(req.Item["pk"].S, req.Item["sk"].S)] = req.Item;
            return new PutItemResponse();
        }

        internal GetItemResponse Get(GetItemRequest req)
        {
            Requests.Add(req);
            _items.TryGetValue((req.Key["pk"].S, req.Key["sk"].S), out var item);
            return new GetItemResponse { Item = item ?? [] };
        }

        internal QueryResponse Query(QueryRequest req)
        {
            Requests.Add(req);
            Assert.Equal("pk = :t", req.KeyConditionExpression);
            var type = req.ExpressionAttributeValues[":t"].S;
            var start = req.ExclusiveStartKey is { Count: > 0 } k ? k["sk"].S : null;
            var matching = _items.Where(kv => kv.Key.Pk == type
                    && (start is null || string.CompareOrdinal(kv.Key.Sk, start) > 0))
                .Select(kv => kv.Value).ToList();
            var page = matching.Take(PageSize).ToList();
            var res = new QueryResponse { Items = [] };
            // As DynamoDB does: the page is cut first, then the filter applies to it.
            foreach (var item in page)
                if (req.FilterExpression is null
                    || (req.FilterExpression == "subject = :s" && item.TryGetValue("subject", out var s)
                        && s.S == req.ExpressionAttributeValues[":s"].S))
                    res.Items.Add(item);
            if (matching.Count > page.Count)
                res.LastEvaluatedKey = new() { ["pk"] = new() { S = type }, ["sk"] = page[^1]["sk"] };
            return res;
        }
    }

    public sealed class FakeS3
    {
        public List<PutObjectRequest> Puts { get; } = [];
        public IAmazonS3 Client { get; }

        public FakeS3() => Client = new S3Client(this);
    }

    private static Bundle Mapped() => new OruToFhirMapper().Map(Hl7Message.Parse(ParserTests.Sample()));

    private static string Json(Resource r) => JsonSerializer.Serialize(r, FhirJson);

    private static Bundle Observations(params (string Id, string Patient)[] obs)
    {
        var b = new Bundle { Type = Bundle.BundleType.Collection };
        foreach (var (id, patient) in obs)
            b.Entry.Add(new Bundle.EntryComponent
            {
                Resource = new Observation
                {
                    Id = id,
                    Status = ObservationStatus.Final,
                    Code = new CodeableConcept { Text = "test" },
                    Subject = new ResourceReference($"Patient/{patient}"),
                },
            });
        return b;
    }

    [Fact]
    public void Dynamo_round_trip()
    {
        var fake = new FakeDynamo();
        var store = new DynamoResultStore(fake.Client, Table);
        var bundle = Mapped();
        store.Save(bundle);

        var original = bundle.Entry.Select(e => e.Resource).OfType<Observation>().First();
        var got = store.Get("Observation", original.Id);
        Assert.NotNull(got);
        Assert.Equal(Json(original), Json(got!));
        Assert.Null(store.Get("Observation", "missing"));
    }

    [Fact]
    public void Dynamo_list_filters_by_subject_in_id_order()
    {
        var fake = new FakeDynamo { PageSize = 10 };
        var store = new DynamoResultStore(fake.Client, Table);
        store.Save(Observations(("o-c", "p1"), ("o-a", "p1"), ("o-b", "p2"), ("o-d", "p1")));

        var hits = store.List("Observation", "Patient/p1");
        Assert.Equal(["o-a", "o-c", "o-d"], hits.Select(r => r.Id));
        Assert.Equal(4, store.List("Observation").Count);
    }

    [Fact]
    public void Dynamo_list_follows_pagination()
    {
        var fake = new FakeDynamo { PageSize = 2 };
        var store = new DynamoResultStore(fake.Client, Table);
        store.Save(Observations(("o-1", "p1"), ("o-2", "p1"), ("o-3", "p1"), ("o-4", "p1"), ("o-5", "p1")));

        Assert.Equal(["o-1", "o-2", "o-3", "o-4", "o-5"], store.List("Observation").Select(r => r.Id));
        Assert.Equal(3, fake.Requests.OfType<QueryRequest>().Count());
    }

    [Fact]
    public async System.Threading.Tasks.Task S3_raw_key_and_body()
    {
        var fake = new FakeS3();
        const string text = "MSH|^~\\&|A|B\rPID|1\r";
        await new S3RawMessageStore(fake.Client, Bucket).SaveAsync(text, CancellationToken.None);

        var put = Assert.Single(fake.Puts);
        Assert.Equal(Bucket, put.BucketName);
        Assert.Equal(text, put.ContentBody);
        Assert.Matches(new Regex(@"^raw/\d{4}/\d{2}/\d{2}/[0-9a-f]{32}\.hl7$"), put.Key);
        Assert.Equal(ServerSideEncryptionMethod.AES256, put.ServerSideEncryptionMethod);
    }

    private static WebApplicationFactory<Program> Host(WebApplicationFactory<Program> f, FakeDynamo? db, FakeS3 s3,
        string? table = Table) =>
        f.WithWebHostBuilder(b =>
        {
            b.UseSetting("Storage:Backend", "dynamodb");
            if (table is not null) b.UseSetting("Storage:DynamoTable", table);
            b.UseSetting("Storage:RawBucket", Bucket);
            b.ConfigureTestServices(s =>
            {
                if (db is not null) s.AddSingleton(db.Client);
                s.AddSingleton(s3.Client);
            });
        });

    [Fact]
    public async System.Threading.Tasks.Task Api_backend_dynamodb_stores_and_serves()
    {
        var db = new FakeDynamo();
        var s3 = new FakeS3();
        using var factory = Host(new WebApplicationFactory<Program>(), db, s3);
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
        Assert.Equal(observations, db.Items.Count(i => i["pk"].S == "Observation"));

        var raw = Assert.Single(s3.Puts);
        Assert.Equal(ParserTests.Sample(), raw.ContentBody);
    }

    [Fact]
    public async System.Threading.Tasks.Task Api_rejected_message_still_kept_raw()
    {
        var s3 = new FakeS3();
        using var factory = Host(new WebApplicationFactory<Program>(), new FakeDynamo(), s3);
        var bad = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|C1|P|2.5.1\rPID|1||\r";

        var res = await factory.CreateClient().PostAsync("/hl7/oru",
            new StringContent(bad, Encoding.UTF8, "x-application/hl7-v2+er7"));

        Assert.Equal((System.Net.HttpStatusCode)422, res.StatusCode);
        Assert.Equal(bad, Assert.Single(s3.Puts).ContentBody);
    }

    [Fact]
    public void Dynamo_backend_without_table_throws()
    {
        using var factory = Host(new WebApplicationFactory<Program>(), null, new FakeS3(), table: null);
        var ex = Record.Exception(() => factory.CreateClient());

        Exception? e = ex;
        while (e is not null && !(e is InvalidOperationException && e.Message.Contains("Storage:DynamoTable")))
            e = e.InnerException;
        Assert.NotNull(e);
    }
}
