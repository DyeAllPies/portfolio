using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace LabGateway.Ingest;

public sealed record GrpcIngestOptions
{
    public int Port { get; init; }
    public string? ServerCert { get; init; }
    public string? ServerKey { get; init; }
    public string? ClientCa { get; init; }
}

/// <summary>The gRPC listener: HTTP/2 over TLS, and a client certificate that chains to our own CA.</summary>
public static class MtlsListener
{
    public const int DefaultHttpPort = 8080;

    public static bool IsTrusted(X509Certificate2 cert, X509Certificate2Collection roots)
    {
        try
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(roots);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.2"));
            if (!chain.Build(cert) || chain.ChainElements.Count == 0) return false;
            var top = chain.ChainElements[^1].Certificate.Thumbprint;
            return roots.Any(r => string.Equals(r.Thumbprint, top, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public static void Configure(KestrelServerOptions k, X509Certificate2 server,
        X509Certificate2Collection roots, int grpcPort, int httpPort, IPAddress address)
    {
        void Bind(int port, Action<ListenOptions> configure)
        {
            if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
                k.ListenAnyIP(port, configure);
            else
                k.Listen(address, port, configure);
        }

        Bind(httpPort, o => o.Protocols = HttpProtocols.Http1);
        Bind(grpcPort, o =>
        {
            o.Protocols = HttpProtocols.Http2;
            o.UseHttps(h =>
            {
                h.ServerCertificate = server;
                h.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
                h.ClientCertificateValidation = (c, _, _) => IsTrusted(c, roots);
            });
        });
    }

    public static (X509Certificate2 server, X509Certificate2Collection roots) LoadPem(GrpcIngestOptions o)
    {
        foreach (var (name, path) in new[]
        {
            ("Ingest:Grpc:ServerCert", o.ServerCert),
            ("Ingest:Grpc:ServerKey", o.ServerKey),
            ("Ingest:Grpc:ClientCa", o.ClientCa),
        })
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new InvalidOperationException(
                    $"gRPC ingest is on (port {o.Port}) but {name} is missing or not a file: '{path}'. Refusing to start without mutual TLS.");
        try
        {
            using var pem = X509Certificate2.CreateFromPemFile(o.ServerCert!, o.ServerKey!);
            // A PEM-loaded key is ephemeral, which Schannel cannot use; re-import it.
            var server = new X509Certificate2(pem.Export(X509ContentType.Pfx));
            var roots = new X509Certificate2Collection();
            roots.ImportFromPemFile(o.ClientCa!);
            if (roots.Count == 0)
                throw new InvalidOperationException($"Ingest:Grpc:ClientCa '{o.ClientCa}' holds no certificate.");
            return (server, roots);
        }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException($"gRPC ingest certificates are unreadable: {ex.Message}", ex);
        }
    }

    /// <summary>Port of the first ';'-separated address: the digits after the last ':'. Uri rejects "http://+:8080".</summary>
    public static int ParseHttpPort(string? urls)
    {
        var first = urls?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (first is null || !first.Contains(':')) return DefaultHttpPort;
        var tail = first[(first.LastIndexOf(':') + 1)..].TrimEnd('/');
        return int.TryParse(tail, out var p) && p is > 0 and <= 65535 ? p : DefaultHttpPort;
    }
}
