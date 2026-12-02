using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LabGateway.Tests;

public class ApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static StringContent Er7(string text) => new(text, Encoding.UTF8, "x-application/hl7-v2+er7");

    [Fact]
    public async System.Threading.Tasks.Task Health_is_ok()
    {
        var res = await factory.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async System.Threading.Tasks.Task Posting_a_message_returns_a_fhir_bundle()
    {
        var res = await factory.CreateClient().PostAsync("/hl7/oru", Er7(ParserTests.Sample()));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/fhir+json", res.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("Bundle", doc.RootElement.GetProperty("resourceType").GetString());
        Assert.Equal(7, doc.RootElement.GetProperty("entry").GetArrayLength());
    }

    [Fact]
    public async System.Threading.Tasks.Task Accept_hl7_returns_an_ack()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/hl7/oru") { Content = Er7(ParserTests.Sample()) };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("x-application/hl7-v2+er7"));
        var res = await factory.CreateClient().SendAsync(req);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("MSA|AA|MSG00001", body);
    }

    [Fact]
    public async System.Threading.Tasks.Task Invalid_message_returns_422_operation_outcome()
    {
        var bad = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|C1|P|2.5.1\rPID|1||\r";
        var res = await factory.CreateClient().PostAsync("/hl7/oru", Er7(bad));
        Assert.Equal((HttpStatusCode)422, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("OperationOutcome", doc.RootElement.GetProperty("resourceType").GetString());
    }

    [Fact]
    public async System.Threading.Tasks.Task Unparseable_message_returns_400_and_an_ar_ack_when_asked()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/hl7/oru") { Content = Er7("not hl7") };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("x-application/hl7-v2+er7"));
        var res = await factory.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("MSA|AR|", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async System.Threading.Tasks.Task Stored_results_are_searchable_by_patient_and_readable_by_id()
    {
        var client = factory.CreateClient();
        await client.PostAsync("/hl7/oru", Er7(ParserTests.Sample()));

        using var search = JsonDocument.Parse(await client.GetStringAsync("/fhir/Observation?patient=pat-SYNTHMRN-SYN000123"));
        Assert.Equal("searchset", search.RootElement.GetProperty("type").GetString());
        Assert.Equal(4, search.RootElement.GetProperty("total").GetInt32());

        var read = await client.GetAsync("/fhir/Patient/pat-SYNTHMRN-SYN000123");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var missing = await client.GetAsync("/fhir/Patient/nope");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
