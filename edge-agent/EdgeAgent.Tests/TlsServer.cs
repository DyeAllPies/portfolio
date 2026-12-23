using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Grpc.Core;
using LabGateway.Ingest;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EdgeAgent.Tests;

/// <summary>What the fake gateway saw.</summary>
internal sealed class Recorder
{
    private readonly object gate = new();
    private readonly List<SubmitRequest> got = new();

    public Func<SubmitRequest, SubmitReply>? Reply { get; set; }

    public int Count { get { lock (gate) return got.Count; } }

    public SubmitRequest First { get { lock (gate) return got[0]; } }

    public void Add(SubmitRequest r) { lock (gate) got.Add(r); }
}

internal sealed class FakeIngest(Recorder recorder) : LabGateway.Ingest.Ingest.IngestBase
{
    public override Task<SubmitReply> Submit(SubmitRequest request, ServerCallContext context)
    {
        recorder.Add(request);
        return Task.FromResult(recorder.Reply?.Invoke(request)
            ?? new SubmitReply { Code = "AA", ControlId = "C1", Ack = "MSH|ACK\rMSA|AA|C1\r" });
    }
}

/// <summary>An in-process gRPC server on 127.0.0.1 that demands a client certificate chaining to a CA.</summary>
internal sealed class TlsServer : IAsyncDisposable
{
    private readonly WebApplication app;

    private TlsServer(WebApplication app, string address, Recorder recorder)
    {
        this.app = app;
        Address = address;
        Recorder = recorder;
    }

    /// <summary>host:port</summary>
    public string Address { get; }

    public Recorder Recorder { get; }

    /// <summary>A loopback port nothing listens on.</summary>
    public static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; }
        finally { l.Stop(); }
    }

    public static async Task<TlsServer> StartAsync(X509Certificate2 server, X509Certificate2 clientCa, int port = 0)
    {
        var roots = new X509Certificate2Collection(clientCa);
        var recorder = new Recorder();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port, o =>
        {
            o.Protocols = HttpProtocols.Http2;
            o.UseHttps(h =>
            {
                h.ServerCertificate = server;
                h.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
                h.ClientCertificateValidation = (c, _, _) => IsTrusted(c, roots);
            });
        }));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(recorder);
        var app = builder.Build();
        app.MapGrpcService<FakeIngest>();
        await app.StartAsync();
        var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new TlsServer(app, new Uri(url).Authority, recorder);
    }

    private static bool IsTrusted(X509Certificate2 cert, X509Certificate2Collection roots)
    {
        try
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(roots);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.ApplicationPolicy.Add(new Oid(TestCerts.ClientAuth));
            return chain.Build(cert);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync() => await app.DisposeAsync();
}
