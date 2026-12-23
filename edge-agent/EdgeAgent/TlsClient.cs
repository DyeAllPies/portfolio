using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;

namespace EdgeAgent;

/// <summary>
/// The agent's TLS client. It trusts only the CA in the CA file (never the
/// system roots), presents the agent certificate, and requires a gateway
/// certificate that chains to that CA, carries the ServerAuth usage and names
/// the expected server name.
///
/// The key-exchange groups are pinned through an OpenSSL config file
/// (<see cref="PqConfig"/>), not through .NET, and .NET does not report the
/// group a handshake negotiated. The handshake line therefore says
/// <c>groups_offered</c>: what the config pinned, not what was negotiated.
/// </summary>
public static class TlsClient
{
    private const string ServerAuth = "1.3.6.1.5.5.7.3.1";

    /// <summary>A gRPC channel to https://<paramref name="gateway"/> with mutual TLS.</summary>
    public static GrpcChannel CreateChannel(string gateway, string caFile, string certFile, string keyFile,
        string serverName, PqMode mode, ILogger log)
    {
        var handler = CreateHandler(caFile, certFile, keyFile, serverName, mode, log);
        // SocketsHttpHandler takes the name it verifies and sends as SNI from the request's Host
        // header, not from SslOptions.TargetHost; so the header carries the server name.
        return GrpcChannel.ForAddress("https://" + gateway,
            new GrpcChannelOptions { HttpHandler = new HostHeaderHandler(serverName, handler), DisposeHttpClient = true });
    }

    private sealed class HostHeaderHandler(string host, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            request.Headers.Host = host;
            return base.SendAsync(request, ct);
        }
    }

    /// <summary>The HTTP handler behind <see cref="CreateChannel"/>.</summary>
    public static SocketsHttpHandler CreateHandler(string caFile, string certFile, string keyFile,
        string serverName, PqMode mode, ILogger log)
    {
        var modeName = PqConfig.Name(mode); // throws for a value outside the enum
        var protocols = mode == PqMode.Off ? SslProtocols.Tls12 | SslProtocols.Tls13 : SslProtocols.Tls13;
        var roots = LoadCa(caFile);
        var client = LoadClientCertificate(certFile, keyFile);
        var groups = PqConfig.Groups(mode);

        var handler = new SocketsHttpHandler();
        handler.SslOptions = new SslClientAuthenticationOptions
        {
            TargetHost = serverName,
            ClientCertificates = [client],
            EnabledSslProtocols = protocols,
            RemoteCertificateValidationCallback = (_, cert, chain, errors) =>
            {
                if (cert is null) return false;
                if ((errors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) != 0)
                    return false;
                using var leaf = new X509Certificate2(cert);
                if (!Trusted(leaf, chain, roots)) return false;
                log.LogInformation(
                    "tls handshake pq={Pq} groups_offered={Groups} server_cert_key={Key} server_cert_sig={Sig}",
                    modeName, groups, leaf.PublicKey.Oid.Value, leaf.SignatureAlgorithm.FriendlyName);
                return true;
            },
        };
        return handler;
    }

    private static bool Trusted(X509Certificate2 leaf, X509Chain? offered, X509Certificate2Collection roots)
    {
        try
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(roots);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ServerAuth));
            if (offered is not null)
                foreach (var e in offered.ChainElements.Skip(1)) chain.ChainPolicy.ExtraStore.Add(e.Certificate);
            if (!chain.Build(leaf) || chain.ChainElements.Count == 0) return false;
            var top = chain.ChainElements[^1].Certificate.Thumbprint;
            return roots.Any(r => string.Equals(r.Thumbprint, top, StringComparison.OrdinalIgnoreCase));
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static X509Certificate2Collection LoadCa(string caFile)
    {
        var roots = new X509Certificate2Collection();
        try
        {
            roots.ImportFromPemFile(caFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            throw new InvalidOperationException($"read CA: {ex.Message}", ex);
        }
        if (roots.Count == 0) throw new InvalidOperationException("CA file has no certificate");
        return roots;
    }

    private static X509Certificate2 LoadClientCertificate(string certFile, string keyFile)
    {
        try
        {
            var pem = X509Certificate2.CreateFromPemFile(certFile, keyFile);
            if (!OperatingSystem.IsWindows()) return pem;
            // A PEM-loaded key is ephemeral, which Schannel cannot use; re-import it.
            try
            {
                using (pem) return X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pfx), null);
            }
            catch (CryptographicException)
            {
                return X509Certificate2.CreateFromPemFile(certFile, keyFile);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            throw new InvalidOperationException($"load client certificate: {ex.Message}", ex);
        }
    }
}
