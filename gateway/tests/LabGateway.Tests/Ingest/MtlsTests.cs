using System.Net;
using System.Net.Security;
using IngestClient = LabGateway.Ingest.Ingest.IngestClient;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using LabGateway.Fhir;
using LabGateway.Ingest;
using LabGateway.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LabGateway.Tests;

internal static class TestCerts
{
    public static X509Certificate2 Ca(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        using var ca = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-5), DateTimeOffset.UtcNow.AddDays(30));
        return Reimport(ca);
    }

    public static X509Certificate2 Leaf(string cn, X509Certificate2? issuer, string? eku, bool server = false,
        DateTimeOffset? notAfter = null)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        if (eku is not null)
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(eku)], false));
        if (server)
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName("localhost");
            req.CertificateExtensions.Add(san.Build());
        }
        var from = DateTimeOffset.UtcNow.AddDays(-2);
        var to = notAfter ?? DateTimeOffset.UtcNow.AddDays(20);
        X509Certificate2 cert;
        if (issuer is null)
            cert = req.CreateSelfSigned(from, to);
        else
        {
            var serial = RandomNumberGenerator.GetBytes(8);
            serial[0] &= 0x7F;
            using var signed = req.Create(issuer, from, to, serial);
            cert = signed.CopyWithPrivateKey(key);
        }
        return Reimport(cert);
    }

    // Windows' Schannel cannot use an ephemeral key; a Pfx round trip makes it usable.
    private static X509Certificate2 Reimport(X509Certificate2 c) => new(c.Export(X509ContentType.Pfx));

    public static X509Certificate2 PublicOnly(X509Certificate2 c) => new(c.Export(X509ContentType.Cert));
}

public sealed class MtlsTests : IAsyncLifetime
{
    private const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuth = "1.3.6.1.5.5.7.3.2";
    private const string Patient = "Patient/pat-SYNTHMRN-SYN000123";

    private readonly X509Certificate2 _ca = TestCerts.Ca("test-ca");
    private readonly X509Certificate2 _rogueCa = TestCerts.Ca("rogue-ca");
    private X509Certificate2 _server = null!;
    private X509Certificate2 _client = null!;
    private X509Certificate2 _rogueClient = null!;
    private X509Certificate2 _noEkuClient = null!;
    private WebApplication _app = null!;
    private InMemoryResultStore _store = null!;
    private string _address = null!;

    public async Task InitializeAsync()
    {
        _server = TestCerts.Leaf("localhost", _ca, ServerAuth, server: true);
        _client = TestCerts.Leaf("agent", _ca, ClientAuth);
        _rogueClient = TestCerts.Leaf("agent", _rogueCa, ClientAuth);
        _noEkuClient = TestCerts.Leaf("agent", _ca, ServerAuth);

        _store = new InMemoryResultStore();
        var roots = new X509Certificate2Collection(TestCerts.PublicOnly(_ca));
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => MtlsListener.Configure(k, _server, roots, 0, 0, IPAddress.Loopback));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<IResultStore>(_store);
        builder.Services.AddSingleton(new OruToFhirMapper(TimeSpan.Zero));
        builder.Services.AddSingleton<OruIngestor>();
        _app = builder.Build();
        _app.MapGrpcService<IngestService>();
        await _app.StartAsync();

        // Two listeners: the HTTP/1 REST one (http) and the gRPC one (https).
        _address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!
            .Addresses.Where(a => a.StartsWith("https://"))
            .Single();
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
    }

    private IngestClient Client(X509Certificate2? clientCert)
    {
        var handler = new SocketsHttpHandler();
        handler.SslOptions.RemoteCertificateValidationCallback = (_, cert, _, _) =>
        {
            if (cert is null) return false;
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(TestCerts.PublicOnly(_ca));
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            return chain.Build(new X509Certificate2(cert));
        };
        if (clientCert is not null)
            handler.SslOptions.LocalCertificateSelectionCallback = (_, _, _, _, _) => clientCert;
        var channel = GrpcChannel.ForAddress(_address, new GrpcChannelOptions { HttpHandler = handler });
        return new IngestClient(channel);
    }

    private static SubmitRequest Req() => new()
    {
        AgentId = "agent-1",
        Source = "a.hl7",
        Hl7 = ByteString.CopyFrom(Encoding.UTF8.GetBytes(ParserTests.Sample())),
    };

    private int Stored() => _store.List("Observation", Patient).Count;

    [Fact]
    public async Task A_client_with_a_cert_from_our_CA_is_accepted()
    {
        var reply = await Client(_client).SubmitAsync(Req());
        Assert.Equal("AA", reply.Code);
        Assert.Equal(4, Stored());
    }

    [Fact]
    public async Task B_a_client_cert_from_a_rogue_CA_is_refused()
    {
        await Assert.ThrowsAsync<RpcException>(async () => await Client(_rogueClient).SubmitAsync(Req()));
        Assert.Equal(0, Stored());
    }

    [Fact]
    public async Task C_a_client_without_a_cert_is_refused()
    {
        await Assert.ThrowsAsync<RpcException>(async () => await Client(null).SubmitAsync(Req()));
        Assert.Equal(0, Stored());
    }

    [Fact]
    public async Task D_a_cert_from_our_CA_without_clientAuth_is_refused()
    {
        await Assert.ThrowsAsync<RpcException>(async () => await Client(_noEkuClient).SubmitAsync(Req()));
        Assert.Equal(0, Stored());
    }

    [Fact]
    public void F_the_test_listeners_bind_loopback_only()
    {
        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        Assert.Equal(2, addresses.Count);
        Assert.All(addresses, a => Assert.True(IPAddress.IsLoopback(IPAddress.Parse(new Uri(a).Host)), a));
    }

    [Theory]
    [InlineData("expired", false)]
    [InlineData("self-signed", false)]
    [InlineData("ca-signed", true)]
    public void E_IsTrusted_judges_against_our_CA_only(string kind, bool expected)
    {
        var cert = kind switch
        {
            "expired" => TestCerts.Leaf("agent", _ca, ClientAuth, notAfter: DateTimeOffset.UtcNow.AddHours(-1)),
            "self-signed" => TestCerts.Leaf("agent", null, ClientAuth),
            _ => _client,
        };
        var roots = new X509Certificate2Collection(TestCerts.PublicOnly(_ca));
        Assert.Equal(expected, MtlsListener.IsTrusted(cert, roots));
    }
}

public class ParseHttpPortTests
{
    [Theory]
    [InlineData("http://+:8080", 8080)]
    [InlineData("http://localhost:18080;https://x:9", 18080)]
    [InlineData(null, 8080)]
    [InlineData("garbage", 8080)]
    public void Takes_the_port_of_the_first_address(string? urls, int expected) =>
        Assert.Equal(expected, MtlsListener.ParseHttpPort(urls));
}
