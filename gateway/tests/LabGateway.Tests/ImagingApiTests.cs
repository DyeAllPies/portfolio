using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LabGateway.Imaging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LabGateway.Tests;

public class ImagingApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Patient = "pat-SYNTHMRN-SYN000123";

    private sealed class FakePacs(IReadOnlyList<DicomStudy> studies, IReadOnlyList<DicomSeries> series,
        Exception? fail = null) : IDicomWebClient
    {
        public System.Threading.Tasks.Task<IReadOnlyList<DicomStudy>> StudiesAsync(CancellationToken ct) =>
            fail is null ? System.Threading.Tasks.Task.FromResult(studies) : throw fail;

        public System.Threading.Tasks.Task<IReadOnlyList<DicomSeries>> SeriesAsync(string studyUid, CancellationToken ct) =>
            System.Threading.Tasks.Task.FromResult(series);
    }

    private static readonly IReadOnlyList<DicomSeries> Series =
    [
        new("2.25.1.1", "CR", 1, "PA", 1),
        new("2.25.1.2", "CR", 2, "LAT", 1),
    ];

    private HttpClient Client(IDicomWebClient? pacs, string? url = "http://localhost:8042/dicom-web") =>
        factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Imaging:PublicDicomWebUrl", url ?? "");
            b.ConfigureServices(s => { if (pacs is not null) s.AddSingleton(pacs); });
        }).CreateClient();

    private static FakePacs Pacs(params DicomStudy[] studies) => new(studies, Series);

    private static DicomStudy Chest(string uid = "2.25.1", string patientId = "SYN000123", string accession = "ACC7001") =>
        new(uid, patientId, "SYNTHMRN", accession, "20261130", "090000", "XR Chest 2 Views", ["CR"], null, null);

    private static System.Threading.Tasks.Task<HttpResponseMessage> PostOrm(HttpClient c, string? text = null,
        bool ack = false)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/hl7/orm")
        {
            Content = new StringContent(text ?? OrmTests.Sample(), Encoding.UTF8, "x-application/hl7-v2+er7"),
        };
        if (ack) req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("x-application/hl7-v2+er7"));
        return c.SendAsync(req);
    }

    private static async System.Threading.Tasks.Task<JsonNode> Json(HttpResponseMessage res) =>
        JsonNode.Parse(await res.Content.ReadAsStringAsync())!;

    [Fact]
    public async System.Threading.Tasks.Task Posting_orm_returns_bundle()
    {
        var res = await PostOrm(Client(null));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await Json(res);
        Assert.Equal("Bundle", (string?)body["resourceType"]);
        Assert.Equal(2, body["entry"]!.AsArray().Count);
    }

    [Fact]
    public async System.Threading.Tasks.Task Invalid_orm_returns_422()
    {
        var res = await PostOrm(Client(null), "MSH|^~\\&|A|B|C|D|20260101||ORM^O01|C1|P|2.5.1\rPID|1||X\rORC|NW\rOBR|1||");
        Assert.Equal((HttpStatusCode)422, res.StatusCode);
        Assert.Equal("OperationOutcome", (string?)(await Json(res))["resourceType"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task Orm_accept_hl7_returns_ack_aa()
    {
        var res = await PostOrm(Client(null), ack: true);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("MSA|AA|ORM00001", body);
        Assert.Contains("ACK^O01^ACK", body);
    }

    [Fact]
    public async System.Threading.Tasks.Task Orm_does_not_overwrite_an_existing_patient()
    {
        var c = Client(null);
        await c.PostAsync("/hl7/oru", new StringContent(ParserTests.Sample(), Encoding.UTF8, "x-application/hl7-v2+er7"));
        var noDob = OrmTests.Sample().Replace("||19850412|F", "||");
        Assert.Equal(HttpStatusCode.OK, (await PostOrm(c, noDob)).StatusCode);
        var patient = await Json(await c.GetAsync($"/fhir/Patient/{Patient}"));
        Assert.Equal("1985-04-12", (string?)patient["birthDate"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task Service_request_search_by_patient()
    {
        var c = Client(null);
        await PostOrm(c);
        var body = await Json(await c.GetAsync($"/fhir/ServiceRequest?patient={Patient}"));
        Assert.Equal(1, (int?)body["total"]);
        Assert.Equal("sr-ACC7001", (string?)body["entry"]![0]!["resource"]!["id"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task Imaging_search_syncs_from_the_pacs_and_matches_golden()
    {
        var c = Client(Pacs(Chest()));
        await PostOrm(c);
        var res = await c.GetAsync($"/fhir/ImagingStudy?patient={Patient}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var actual = await Json(res);
        Assert.Equal(1, (int?)actual["total"]);
        var golden = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "imagingstudy-searchset.json")));
        Assert.True(JsonNode.DeepEquals(golden, actual), actual.ToJsonString());
    }

    [Fact]
    public async System.Threading.Tasks.Task Imaging_search_filters_by_patient()
    {
        var c = Client(Pacs(Chest(), Chest("2.25.2", "SYN000999", "ACC7002")));
        var body = await Json(await c.GetAsync($"/fhir/ImagingStudy?patient={Patient}"));
        Assert.Equal(1, (int?)body["total"]);
        Assert.Equal("img-2.25.1", (string?)body["entry"]![0]!["resource"]!["id"]);
        var all = await Json(await c.GetAsync("/fhir/ImagingStudy"));
        Assert.Equal(2, (int?)all["total"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task Study_points_at_the_order_only_after_the_orm_is_posted()
    {
        var c = Client(Pacs(Chest()));
        var before = await Json(await c.GetAsync($"/fhir/ImagingStudy?patient={Patient}"));
        Assert.Null(before["entry"]![0]!["resource"]!["basedOn"]);
        await PostOrm(c);
        var after = await Json(await c.GetAsync($"/fhir/ImagingStudy?patient={Patient}"));
        Assert.Equal("ServiceRequest/sr-ACC7001", (string?)after["entry"]![0]!["resource"]!["basedOn"]![0]!["reference"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task Pacs_down_gives_502_operation_outcome()
    {
        var c = Client(new FakePacs([], [], new HttpRequestException("connection refused")));
        var res = await c.GetAsync("/fhir/ImagingStudy");
        Assert.Equal(HttpStatusCode.BadGateway, res.StatusCode);
        var body = await Json(res);
        Assert.Equal("OperationOutcome", (string?)body["resourceType"]);
        Assert.Equal("transient", (string?)body["issue"]![0]!["code"]);
        Assert.Contains("connection refused", (string?)body["issue"]![0]!["diagnostics"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task No_pacs_configured_gives_empty_searchset()
    {
        var res = await Client(null, url: null).GetAsync("/fhir/ImagingStudy");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(0, (int?)(await Json(res))["total"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task Resync_is_idempotent()
    {
        var c = Client(Pacs(Chest()));
        for (var i = 0; i < 2; i++)
            Assert.Equal(1, (int?)(await Json(await c.GetAsync("/fhir/ImagingStudy")))["total"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task Endpoint_is_readable_after_sync()
    {
        var c = Client(Pacs(Chest()));
        await c.GetAsync("/fhir/ImagingStudy");
        var res = await c.GetAsync("/fhir/Endpoint/orthanc-dicomweb");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await Json(res);
        Assert.Equal("http://localhost:8042/dicom-web", (string?)body["address"]);
        Assert.Equal("dicom-wado-rs", (string?)body["connectionType"]!["code"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task Imaging_study_is_readable_by_id()
    {
        var c = Client(Pacs(Chest()));
        await c.GetAsync("/fhir/ImagingStudy");
        var body = await Json(await c.GetAsync("/fhir/ImagingStudy/img-2.25.1"));
        Assert.Equal("ImagingStudy", (string?)body["resourceType"]);
    }
}
