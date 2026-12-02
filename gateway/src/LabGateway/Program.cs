using System.Net;
using System.Text;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.Lambda.AspNetCoreServer.Hosting;
using Amazon.S3;
using MongoDB.Driver;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using LabGateway.Fhir;
using LabGateway.Hl7;
using LabGateway.Imaging;
using LabGateway.Ingest;
using LabGateway.Storage;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAWSLambdaHosting(LambdaEventSource.HttpApi);
var mongoDatabase = builder.Configuration["Storage:MongoDatabase"] is { Length: > 0 } md ? md : "labgateway";
// The AWS clients are lazy: building one throws where no region is configured.
if (string.Equals(builder.Configuration["Storage:Backend"], "dynamodb", StringComparison.OrdinalIgnoreCase))
{
    var table = builder.Configuration["Storage:DynamoTable"];
    if (string.IsNullOrEmpty(table))
        throw new InvalidOperationException("Storage:DynamoTable is required when Storage:Backend is dynamodb.");
    builder.Services.TryAddSingleton<IAmazonDynamoDB>(_ => new AmazonDynamoDBClient());
    builder.Services.AddSingleton<IResultStore>(sp => new DynamoResultStore(sp.GetRequiredService<IAmazonDynamoDB>(), table));
}
else if (string.Equals(builder.Configuration["Storage:Backend"], "mongodb", StringComparison.OrdinalIgnoreCase))
{
    var mongoUrl = builder.Configuration["Storage:MongoUrl"];
    if (string.IsNullOrEmpty(mongoUrl))
        throw new InvalidOperationException("Storage:MongoUrl is required when Storage:Backend is mongodb.");
    // The driver connects on first use.
    builder.Services.TryAddSingleton<IMongoClient>(_ => new MongoClient(mongoUrl));
    builder.Services.AddSingleton<IResultStore>(sp => new MongoResultStore(
        sp.GetRequiredService<IMongoClient>().GetDatabase(mongoDatabase)));
}
else
    builder.Services.AddSingleton<IResultStore, InMemoryResultStore>();
if (builder.Configuration["Storage:RawBucket"] is { Length: > 0 } rawBucket)
{
    builder.Services.TryAddSingleton<IAmazonS3>(_ => new AmazonS3Client());
    builder.Services.AddSingleton<IRawMessageStore>(sp => new S3RawMessageStore(sp.GetRequiredService<IAmazonS3>(), rawBucket));
}
else if (string.Equals(builder.Configuration["Storage:Backend"], "mongodb", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IRawMessageStore>(sp => new MongoRawMessageStore(
        sp.GetRequiredService<IMongoClient>().GetDatabase(mongoDatabase)));
else
    builder.Services.AddSingleton<IRawMessageStore, NoRawMessageStore>();
builder.Services.AddSingleton(new OruToFhirMapper(
    TimeSpan.Parse(builder.Configuration["Gateway:DefaultOffset"] ?? "00:00")));

builder.Services.AddSingleton<OruIngestor>();
builder.Services.AddGrpc();

var grpcOptions = builder.Configuration.GetSection("Ingest:Grpc").Get<GrpcIngestOptions>() ?? new GrpcIngestOptions();
if (grpcOptions.Port > 0)
{
    var (serverCert, clientRoots) = MtlsListener.LoadPem(grpcOptions);
    var httpPort = MtlsListener.ParseHttpPort(
        builder.Configuration["ASPNETCORE_URLS"] ?? builder.Configuration["urls"]);
    // The container's compose port mapping needs every interface.
    builder.WebHost.ConfigureKestrel(k =>
        MtlsListener.Configure(k, serverCert, clientRoots, grpcOptions.Port, httpPort, IPAddress.Any));
}

builder.Services.AddGraphQLServer().AddQueryType<LabGateway.GraphQl.Query>();

var offset = TimeSpan.Parse(builder.Configuration["Gateway:DefaultOffset"] ?? "00:00");
var dicomWebUrl = builder.Configuration["Imaging:DicomWebUrl"] ?? "";
var publicUrl = builder.Configuration["Imaging:PublicDicomWebUrl"];
builder.Services.AddSingleton(new ImagingOptions(
    string.IsNullOrEmpty(publicUrl) ? dicomWebUrl : publicUrl,
    builder.Configuration["Imaging:PatientAuthority"] is { Length: > 0 } auth ? auth : "SYNTHMRN"));
builder.Services.AddSingleton(new DicomToFhirMapper(offset));
builder.Services.AddSingleton(new OrmToFhirMapper(offset));
if (dicomWebUrl.Length > 0)
    builder.Services.AddHttpClient<IDicomWebClient, DicomWebClient>(c =>
    {
        c.BaseAddress = new Uri(dicomWebUrl);
        c.Timeout = TimeSpan.FromSeconds(10);
    });
// A factory: a bare IDicomWebClient? parameter does not resolve to null in DI.
builder.Services.AddSingleton(sp => new ImagingSync(sp.GetService<IDicomWebClient>(),
    sp.GetRequiredService<IResultStore>(), sp.GetRequiredService<DicomToFhirMapper>(),
    sp.GetRequiredService<ImagingOptions>()));

var app = builder.Build();
var fhirJson = new JsonSerializerOptions().ForFhir(ModelInfo.ModelInspector).Pretty();

IResult Fhir(Resource resource, int status = 200) =>
    Results.Text(JsonSerializer.Serialize(resource, fhirJson), "application/fhir+json", Encoding.UTF8, status);

IResult Outcome(int status, IEnumerable<ValidationIssue> issues, OperationOutcome.IssueType type) =>
    Fhir(new OperationOutcome
    {
        Issue = issues.Select(i => new OperationOutcome.IssueComponent
        {
            Severity = OperationOutcome.IssueSeverity.Error,
            Code = type,
            Diagnostics = i.Message,
            Expression = [i.Location],
        }).ToList(),
    }, status);

static bool WantsAck(HttpRequest req) =>
    req.Headers.Accept.Any(a => a is not null && a.Contains("hl7-v2", StringComparison.OrdinalIgnoreCase));

IResult Ack(Hl7Message? msg, string code, IEnumerable<ValidationIssue>? issues, int status) =>
    Results.Text(AckBuilder.Build(msg, code, issues), "x-application/hl7-v2+er7", Encoding.UTF8, status);

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// Takes one ER7-encoded ORU^R01. Returns the FHIR Bundle, or an HL7 ACK when
// the caller's Accept header asks for hl7-v2.
app.MapPost("/hl7/oru", async (HttpRequest req, OruIngestor ingestor, IRawMessageStore raw, CancellationToken ct) =>
{
    using var reader = new StreamReader(req.Body, Encoding.UTF8);
    var text = await reader.ReadToEndAsync();
    await raw.SaveAsync(text, ct);
    var o = ingestor.Process(text);

    return o.Code switch
    {
        "AR" => WantsAck(req) ? Ack(null, "AR", o.Issues, 400) : Outcome(400, o.Issues, OperationOutcome.IssueType.Structure),
        "AE" => WantsAck(req) ? Ack(o.Message, "AE", o.Issues, 422) : Outcome(422, o.Issues, OperationOutcome.IssueType.Invalid),
        _ => WantsAck(req) ? Ack(o.Message, "AA", null, 200) : Fhir(o.Bundle!),
    };
});

// Takes one ER7-encoded ORM^O01 imaging order and maps it to a ServiceRequest.
app.MapPost("/hl7/orm", async (HttpRequest req, OrmToFhirMapper mapper, IResultStore store,
    IRawMessageStore raw, CancellationToken ct) =>
{
    using var reader = new StreamReader(req.Body, Encoding.UTF8);
    var text = await reader.ReadToEndAsync();
    await raw.SaveAsync(text, ct);

    Hl7Message msg;
    try { msg = Hl7Message.Parse(text); }
    catch (Hl7ParseException ex)
    {
        var issue = new[] { new ValidationIssue("message", ex.Message) };
        return WantsAck(req) ? Ack(null, "AR", issue, 400) : Outcome(400, issue, OperationOutcome.IssueType.Structure);
    }

    var issues = OrmValidator.Validate(msg);
    if (issues.Count > 0)
        return WantsAck(req) ? Ack(msg, "AE", issues, 422) : Outcome(422, issues, OperationOutcome.IssueType.Invalid);

    var bundle = mapper.Map(msg);
    // An order must not overwrite a richer patient that a lab message stored.
    var toSave = new Bundle { Type = Bundle.BundleType.Collection };
    foreach (var e in bundle.Entry)
        if (e.Resource is not Patient p || store.Get("Patient", p.Id) is null)
            toSave.Entry.Add(e);
    store.Save(toSave);
    return WantsAck(req) ? Ack(msg, "AA", null, 200) : Fhir(bundle);
});

app.MapGet("/fhir/{type}/{id}", (string type, string id, IResultStore store) =>
    store.Get(type, id) is { } r
        ? Fhir(r)
        : Outcome(404, [new ValidationIssue($"{type}/{id}", "Not found.")], OperationOutcome.IssueType.NotFound));

Bundle Searchset(string type, string? patient, string? subject, IResultStore store)
{
    var subjectRef = subject ?? (patient is null ? null : patient.Contains('/') ? patient : $"Patient/{patient}");
    var hits = store.List(type, subjectRef);
    var bundle = new Bundle { Type = Bundle.BundleType.Searchset, Total = hits.Count };
    foreach (var r in hits)
        bundle.Entry.Add(new Bundle.EntryComponent
        {
            FullUrl = $"{OruToFhirMapper.BaseUrl}{r.TypeName}/{r.Id}",
            Resource = r,
            Search = new Bundle.SearchComponent { Mode = Bundle.SearchEntryMode.Match },
        });
    return bundle;
}

// Search: /fhir/Observation?patient=pat-x or ?subject=Patient/pat-x
app.MapGet("/fhir/{type}", (string type, string? patient, string? subject, IResultStore store) =>
    Fhir(Searchset(type, patient, subject, store)));

// Imaging search first pulls the studies from the PACS (when one is configured).
app.MapGet("/fhir/ImagingStudy", async (string? patient, string? subject, IResultStore store, ImagingSync sync,
    CancellationToken ct) =>
{
    try { await sync.SyncAsync(ct); }
    catch (Exception ex) when (ex is HttpRequestException or DicomWebException or TaskCanceledException)
    {
        return Outcome(502, [new ValidationIssue("ImagingStudy", $"PACS unavailable: {ex.Message}")],
            OperationOutcome.IssueType.Transient);
    }
    return Fhir(Searchset("ImagingStudy", patient, subject, store));
});

app.MapGraphQL();
app.MapGrpcService<IngestService>();

app.Run();

public partial class Program;
