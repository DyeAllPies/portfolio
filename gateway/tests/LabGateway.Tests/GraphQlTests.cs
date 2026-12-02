using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LabGateway.Tests;

public class GraphQlTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static StringContent Er7(string text) => new(text, Encoding.UTF8, "x-application/hl7-v2+er7");

    private static string SecondMessage() => ParserTests.Sample()
        .Replace("SYN000123", "SYN000456")
        .Replace("MSG00001", "MSG00002")
        .Replace("TESTPATIENT", "OTHERPATIENT");

    private async Task<HttpClient> SeededClient()
    {
        var client = factory.CreateClient();
        // Posting the same ids again overwrites, so each test can seed freely.
        Assert.True((await client.PostAsync("/hl7/oru", Er7(ParserTests.Sample()))).IsSuccessStatusCode);
        Assert.True((await client.PostAsync("/hl7/oru", Er7(SecondMessage()))).IsSuccessStatusCode);
        return client;
    }

    private static async Task<JsonDocument> Gql(HttpClient client, string query, object? variables = null)
    {
        var body = JsonSerializer.Serialize(new { query, variables });
        var res = await client.PostAsync("/graphql", new StringContent(body, Encoding.UTF8, "application/json"));
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
    }

    private static void NoErrors(JsonDocument doc) =>
        Assert.False(doc.RootElement.TryGetProperty("errors", out var e), e.ToString());

    [Fact]
    public async Task Patients_lists_both_with_total_count()
    {
        var client = await SeededClient();
        using var doc = await Gql(client, "{ patients { totalCount nodes { id mrn } } }");
        NoErrors(doc);
        var p = doc.RootElement.GetProperty("data").GetProperty("patients");
        Assert.Equal(2, p.GetProperty("totalCount").GetInt32());
        var ids = p.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("id").GetString()).ToArray();
        Assert.Equal(["pat-SYNTHMRN-SYN000123", "pat-SYNTHMRN-SYN000456"], ids);
    }

    [Fact]
    public async Task Patients_page_size_and_cursor()
    {
        var client = await SeededClient();
        using var first = await Gql(client, "{ patients(first: 1) { nodes { id } pageInfo { hasNextPage endCursor } } }");
        NoErrors(first);
        var p1 = first.RootElement.GetProperty("data").GetProperty("patients");
        Assert.Equal(1, p1.GetProperty("nodes").GetArrayLength());
        Assert.Equal("pat-SYNTHMRN-SYN000123", p1.GetProperty("nodes")[0].GetProperty("id").GetString());
        Assert.True(p1.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean());
        var cursor = p1.GetProperty("pageInfo").GetProperty("endCursor").GetString();

        using var second = await Gql(client,
            "query($c: String) { patients(first: 1, after: $c) { nodes { id } pageInfo { hasNextPage } } }",
            new { c = cursor });
        NoErrors(second);
        var p2 = second.RootElement.GetProperty("data").GetProperty("patients");
        Assert.Equal(1, p2.GetProperty("nodes").GetArrayLength());
        Assert.Equal("pat-SYNTHMRN-SYN000456", p2.GetProperty("nodes")[0].GetProperty("id").GetString());
        Assert.False(p2.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean());
    }

    [Fact]
    public async Task Patients_filtered_by_family()
    {
        var client = await SeededClient();
        using var doc = await Gql(client, "{ patients(family: \"other\") { totalCount nodes { id family } } }");
        NoErrors(doc);
        var p = doc.RootElement.GetProperty("data").GetProperty("patients");
        Assert.Equal(1, p.GetProperty("totalCount").GetInt32());
        Assert.Equal("pat-SYNTHMRN-SYN000456", p.GetProperty("nodes")[0].GetProperty("id").GetString());
        Assert.Equal("OTHERPATIENT", p.GetProperty("nodes")[0].GetProperty("family").GetString());
    }

    [Fact]
    public async Task Patient_by_id_with_and_without_prefix_and_null_when_missing()
    {
        var client = await SeededClient();
        foreach (var id in new[] { "pat-SYNTHMRN-SYN000123", "Patient/pat-SYNTHMRN-SYN000123" })
        {
            using var doc = await Gql(client,
                "query($id: ID!) { patient(id: $id) { mrn birthDate gender } }", new { id });
            NoErrors(doc);
            var p = doc.RootElement.GetProperty("data").GetProperty("patient");
            Assert.Equal("SYN000123", p.GetProperty("mrn").GetString());
            Assert.Equal("1985-04-12", p.GetProperty("birthDate").GetString());
            Assert.Equal("female", p.GetProperty("gender").GetString());
        }

        using var missing = await Gql(client, "{ patient(id: \"nope\") { id } }");
        NoErrors(missing);
        Assert.Equal(JsonValueKind.Null, missing.RootElement.GetProperty("data").GetProperty("patient").ValueKind);
    }

    private const string ObsQuery = """
        query($p: ID!, $abn: Boolean, $code: String) {
          observations(patientId: $p, abnormalOnly: $abn, code: $code) {
            totalCount
            nodes { code display value unit referenceRange flag abnormal }
          }
        }
        """;

    [Fact]
    public async Task Observations_all_for_a_patient()
    {
        var client = await SeededClient();
        using var doc = await Gql(client, ObsQuery, new { p = "pat-SYNTHMRN-SYN000123" });
        NoErrors(doc);
        var o = doc.RootElement.GetProperty("data").GetProperty("observations");
        Assert.Equal(4, o.GetProperty("totalCount").GetInt32());
        Assert.Equal(4, o.GetProperty("nodes").GetArrayLength());
        var hb = o.GetProperty("nodes").EnumerateArray().Single(n => n.GetProperty("code").GetString() == "718-7");
        Assert.False(string.IsNullOrEmpty(hb.GetProperty("display").GetString()));
        Assert.Equal("10.9", hb.GetProperty("value").GetString());
        Assert.Equal("g/dL", hb.GetProperty("unit").GetString());
        Assert.False(string.IsNullOrEmpty(hb.GetProperty("referenceRange").GetString()));
    }

    [Fact]
    public async Task Observations_abnormal_only()
    {
        var client = await SeededClient();
        using var doc = await Gql(client, ObsQuery, new { p = "pat-SYNTHMRN-SYN000123", abn = true });
        NoErrors(doc);
        var o = doc.RootElement.GetProperty("data").GetProperty("observations");
        Assert.Equal(2, o.GetProperty("totalCount").GetInt32());
        var nodes = o.GetProperty("nodes").EnumerateArray().ToArray();
        Assert.Equal(["718-7", "777-3"], nodes.Select(n => n.GetProperty("code").GetString()).Order().ToArray());
        Assert.All(nodes, n => Assert.True(n.GetProperty("abnormal").GetBoolean()));
    }

    [Fact]
    public async Task Observations_filtered_by_code()
    {
        var client = await SeededClient();
        using var doc = await Gql(client, ObsQuery, new { p = "Patient/pat-SYNTHMRN-SYN000123", code = "2345-7" });
        NoErrors(doc);
        var o = doc.RootElement.GetProperty("data").GetProperty("observations");
        Assert.Equal(1, o.GetProperty("nodes").GetArrayLength());
        Assert.Equal("2345-7", o.GetProperty("nodes")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Observations_unknown_patient_is_empty()
    {
        var client = await SeededClient();
        using var doc = await Gql(client, ObsQuery, new { p = "pat-unknown" });
        NoErrors(doc);
        var o = doc.RootElement.GetProperty("data").GetProperty("observations");
        Assert.Equal(0, o.GetProperty("totalCount").GetInt32());
        Assert.Equal(0, o.GetProperty("nodes").GetArrayLength());
    }

    [Fact]
    public async Task Schema_exposes_the_documented_queries()
    {
        var client = factory.CreateClient();
        using var doc = await Gql(client, "{ __schema { queryType { fields { name } } } }");
        NoErrors(doc);
        var names = doc.RootElement.GetProperty("data").GetProperty("__schema").GetProperty("queryType")
            .GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("name").GetString()).ToArray();
        Assert.Contains("patients", names);
        Assert.Contains("patient", names);
        Assert.Contains("observations", names);
    }
}
