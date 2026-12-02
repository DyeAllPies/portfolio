using System.Text;
using IngestClient = LabGateway.Ingest.Ingest.IngestClient;
using Google.Protobuf;
using Grpc.Net.Client;
using LabGateway.Ingest;
using LabGateway.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LabGateway.Tests;

public sealed class IngestServiceTests : IDisposable
{
    private const string Patient = "Patient/pat-SYNTHMRN-SYN000123";
    private readonly WebApplicationFactory<Program> _factory;

    public IngestServiceTests() => _factory = new WebApplicationFactory<Program>();

    public void Dispose() => _factory.Dispose();

    private IngestClient Client()
    {
        var channel = GrpcChannel.ForAddress("http://localhost",
            new GrpcChannelOptions { HttpClient = _factory.CreateDefaultClient() });
        return new IngestClient(channel);
    }

    private static SubmitRequest Req(string text) => new()
    {
        AgentId = "agent-1",
        Source = "a.hl7",
        Hl7 = ByteString.CopyFrom(Encoding.UTF8.GetBytes(text)),
    };

    private int Stored() =>
        _factory.Services.GetRequiredService<IResultStore>().List("Observation", Patient).Count;

    [Fact]
    public async Task Valid_sample_is_accepted_and_stored()
    {
        var reply = await Client().SubmitAsync(Req(ParserTests.Sample()));
        Assert.Equal("AA", reply.Code);
        Assert.Equal("MSG00001", reply.ControlId);
        Assert.Contains("MSA|AA|MSG00001", reply.Ack);
        Assert.Equal(4, Stored());
    }

    [Fact]
    public async Task Invalid_message_gets_an_AE_reply_and_is_not_stored()
    {
        var bad = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|C1|P|2.5.1\rPID|1||\r";
        var reply = await Client().SubmitAsync(Req(bad));
        Assert.Equal("AE", reply.Code);
        Assert.Equal("C1", reply.ControlId);
        Assert.Contains("ERR|", reply.Ack);
        Assert.Equal(0, Stored());
    }

    [Fact]
    public async Task Unparseable_message_gets_an_AR_reply()
    {
        var reply = await Client().SubmitAsync(Req("not hl7"));
        Assert.Equal("AR", reply.Code);
        Assert.Equal("", reply.ControlId);
        Assert.Contains("MSA|AR|", reply.Ack);
    }

    [Fact]
    public async Task Same_message_twice_is_idempotent()
    {
        var client = Client();
        var first = await client.SubmitAsync(Req(ParserTests.Sample()));
        var second = await client.SubmitAsync(Req(ParserTests.Sample()));
        Assert.Equal("AA", first.Code);
        Assert.Equal("AA", second.Code);
        Assert.Equal(4, Stored());
    }
}
