using System.Text;
using IngestClient = LabGateway.Ingest.Ingest.IngestClient;

namespace EdgeAgent.Tests;

/// <summary>The forwarder over real mutual TLS, through <see cref="TlsClient"/>, against an in-process gRPC server.</summary>
public sealed class ForwardTlsTests : TempDirTest
{
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("MSH|^~\\&|A|B|C|D|2026||ORU^R01|MSG1|P|2.5.1\rPID|1\r");

    private readonly Issued ca = TestCerts.Ca("test-ca");
    private readonly Issued rogueCa = TestCerts.Ca("rogue-ca");

    private (Spool spool, Forwarder fwd, RecordingLogger log) Agent(string address, Issued agent, TimeSpan? timeout = null, string serverName = "localhost")
    {
        var files = TestCerts.WriteClient(NewDir(), ca, agent);
        var log = new RecordingLogger();
        var channel = TlsClient.CreateChannel(address, files.ca, files.cert, files.key, serverName, PqMode.Preferred, log);
        var spool = Spool.Open(NewDir());
        var t = timeout ?? TimeSpan.FromSeconds(5);
        var fwd = new Forwarder
        {
            Spool = spool,
            Submitter = new GrpcIngestSubmitter(new IngestClient(channel), t),
            AgentId = "test-agent",
            Timeout = t,
        };
        return (spool, fwd, log);
    }

    private Issued GoodAgent() => TestCerts.Leaf("edge-agent", ca, TestCerts.ClientAuth);

    private Task<TlsServer> Server(Issued cert, Issued? clientCa = null, int port = 0) =>
        TlsServer.StartAsync(cert.Cert, TestCerts.PublicOnly(clientCa ?? ca), port);

    [Fact]
    public async Task PassGoodCert()
    {
        await using var srv = await Server(TestCerts.Leaf("gateway", ca, TestCerts.ServerAuth, "localhost"));
        var (spool, fwd, _) = Agent(srv.Address, GoodAgent());
        spool.Add(Body);
        var sent = await fwd.Pass(CancellationToken.None);
        Assert.Equal(1, sent);
        Assert.Equal(1, srv.Recorder.Count);
        Assert.Equal(Body, srv.Recorder.First.Hl7.ToByteArray());
        Assert.Equal("test-agent", srv.Recorder.First.AgentId);
        Assert.NotEmpty(srv.Recorder.First.Source);
        Assert.Equal(0, spool.Counts().Pending);
    }

    [Fact]
    public async Task HandshakeLineCarriesPqAndGroupsOffered()
    {
        await using var srv = await Server(TestCerts.Leaf("gateway", ca, TestCerts.ServerAuth, "localhost"));
        var (spool, fwd, log) = Agent(srv.Address, GoodAgent());
        spool.Add(Body);
        await fwd.Pass(CancellationToken.None);
        string line;
        lock (log.Lines) line = Assert.Single(log.Lines, l => l.Contains("tls handshake"));
        Assert.Contains("pq=preferred", line);
        Assert.Contains("groups_offered=X25519MLKEM768:X25519", line);
        Assert.Contains("server_cert_key=1.2.840.10045.2.1", line);
        Assert.Contains("server_cert_sig=", line);
        Assert.DoesNotContain("\n", line);
    }

    [Fact]
    public async Task PassRogueCertKeepsMessage()
    {
        // The gateway's certificate comes from a CA the agent does not trust.
        await using var srv = await Server(TestCerts.Leaf("gateway", rogueCa, TestCerts.ServerAuth, "localhost"));
        var (spool, fwd, _) = Agent(srv.Address, GoodAgent());
        spool.Add(Body);
        await Assert.ThrowsAnyAsync<Exception>(() => fwd.Pass(CancellationToken.None));
        Assert.Equal(0, srv.Recorder.Count);
        Assert.Equal(1, spool.Counts().Pending);
    }

    [Fact]
    public async Task ServerRefusesARogueAgentCertificate()
    {
        await using var srv = await Server(TestCerts.Leaf("gateway", ca, TestCerts.ServerAuth, "localhost"));
        var (spool, fwd, _) = Agent(srv.Address, TestCerts.Leaf("edge-agent", rogueCa, TestCerts.ClientAuth));
        spool.Add(Body);
        await Assert.ThrowsAnyAsync<Exception>(() => fwd.Pass(CancellationToken.None));
        Assert.Equal(0, srv.Recorder.Count);
        Assert.Equal(1, spool.Counts().Pending);
    }

    [Fact]
    public async Task NameMismatchKeepsMessage()
    {
        // Trusted CA, but the certificate names another host than -server-name.
        await using var srv = await Server(TestCerts.Leaf("gateway", ca, TestCerts.ServerAuth, "other.example"));
        var (spool, fwd, _) = Agent(srv.Address, GoodAgent());
        spool.Add(Body);
        await Assert.ThrowsAnyAsync<Exception>(() => fwd.Pass(CancellationToken.None));
        Assert.Equal(0, srv.Recorder.Count);
        Assert.Equal(1, spool.Counts().Pending);
    }

    [Fact]
    public async Task PassGatewayDownThenUp()
    {
        var port = TlsServer.FreePort();
        var (spool, fwd, _) = Agent($"127.0.0.1:{port}", GoodAgent(), TimeSpan.FromSeconds(2));
        spool.Add(Body);

        await Assert.ThrowsAnyAsync<Exception>(() => fwd.Pass(CancellationToken.None));
        Assert.Equal(1, spool.Counts().Pending);

        await using var srv = await Server(TestCerts.Leaf("gateway", ca, TestCerts.ServerAuth, "localhost"), port: port);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (spool.Counts().Pending != 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "message not delivered after the gateway came back");
            try { await fwd.Pass(CancellationToken.None); } catch (Exception) { }
            await Task.Delay(50);
        }
        Assert.Equal(1, srv.Recorder.Count);
        Assert.Equal(Body, srv.Recorder.First.Hl7.ToByteArray());
    }
}
