using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace EdgeAgent.Tests;

/// <summary>A test certificate with a usable private key, and its PEM text.</summary>
internal sealed record Issued(X509Certificate2 Cert, string CertPem, string KeyPem);

/// <summary>
/// Test-only ECDSA P-256 certificates. The validation logic under test does not
/// depend on the signature algorithm, and the platform's ML-DSA support for
/// TLS is not assumed here.
/// </summary>
internal static class TestCerts
{
    public const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    public const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    public static Issued Ca(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        using var ca = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-5), DateTimeOffset.UtcNow.AddDays(30));
        return new Issued(Reimport(ca), ca.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem());
    }

    public static Issued Leaf(string cn, Issued issuer, string? eku, params string[] dns)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        if (eku is not null)
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(eku)], false));
        if (dns.Length > 0)
        {
            var san = new SubjectAlternativeNameBuilder();
            foreach (var d in dns) san.AddDnsName(d);
            req.CertificateExtensions.Add(san.Build());
        }
        var serial = RandomNumberGenerator.GetBytes(8);
        serial[0] &= 0x7F;
        using var signed = req.Create(issuer.Cert, DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(20), serial);
        using var withKey = signed.CopyWithPrivateKey(key);
        return new Issued(Reimport(withKey), signed.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem());
    }

    // Windows' Schannel cannot use an ephemeral key; a Pfx round trip makes it usable.
    private static X509Certificate2 Reimport(X509Certificate2 c) => X509CertificateLoader.LoadPkcs12(c.Export(X509ContentType.Pfx), null);

    public static X509Certificate2 PublicOnly(Issued c) => X509CertificateLoader.LoadCertificate(c.Cert.RawData);

    /// <summary>Writes the agent's files: ca.crt (the trusted CA), agent.crt and agent.key.</summary>
    public static (string ca, string cert, string key) WriteClient(string dir, Issued ca, Issued agent)
    {
        var p = (string n) => Path.Combine(dir, n);
        File.WriteAllText(p("ca.crt"), ca.CertPem);
        File.WriteAllText(p("agent.crt"), agent.CertPem);
        File.WriteAllText(p("agent.key"), agent.KeyPem);
        return (p("ca.crt"), p("agent.crt"), p("agent.key"));
    }
}
