using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace EdgeAgent;

/// <summary>
/// Makes a throwaway CA and the gateway and agent certificates signed by it,
/// every key ML-DSA-65 (FIPS 204), the CA's signatures included. For
/// development and the compose test only; production never uses it.
/// </summary>
public static class DevPki
{
    private const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    /// <summary>
    /// Writes ca.crt, ca.key, gateway.crt/.key and agent.crt/.key into
    /// <paramref name="dir"/>. On Unix the directory is mode 0755 and every
    /// file 0644, keys included: this is a dev CA and the compose containers
    /// read the volume as different users.
    /// </summary>
    public static void WriteAll(string dir, DateTimeOffset now)
    {
        if (!MLDsa.IsSupported)
            throw new PlatformNotSupportedException(
                "ML-DSA is not available on this host (needs OpenSSL 3.5 or newer, or a Windows build with CNG post-quantum support)");
        var notBefore = now.AddHours(-1);
        var notAfter = notBefore.AddDays(365);
        Directory.CreateDirectory(dir);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        using var caKey = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var caReq = new CertificateRequest("CN=portfolio dev CA", caKey);
        caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        caReq.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, true));
        var caName = new X500DistinguishedName("CN=portfolio dev CA");
        var signer = X509SignatureGenerator.CreateForMLDsa(caKey);
        using var ca = caReq.Create(caName, signer, notBefore, notAfter, Serial());

        var gw = Leaf("gateway", caName, signer, notBefore, notAfter, ServerAuth,
            san =>
            {
                san.AddDnsName("gateway");
                san.AddDnsName("localhost");
                san.AddIpAddress(IPAddress.Parse("127.0.0.1"));
            });
        var ag = Leaf("edge-agent", caName, signer, notBefore, notAfter, ClientAuth, null);

        Write(dir, "ca.crt", Pem("CERTIFICATE", ca.RawData));
        Write(dir, "ca.key", Pem("PRIVATE KEY", caKey.ExportPkcs8PrivateKey()));
        Write(dir, "gateway.crt", Pem("CERTIFICATE", gw.cert));
        Write(dir, "gateway.key", Pem("PRIVATE KEY", gw.key));
        Write(dir, "agent.crt", Pem("CERTIFICATE", ag.cert));
        Write(dir, "agent.key", Pem("PRIVATE KEY", ag.key));
    }

    private static (byte[] cert, byte[] key) Leaf(string cn, X500DistinguishedName issuer, X509SignatureGenerator signer,
        DateTimeOffset notBefore, DateTimeOffset notAfter, string eku, Action<SubjectAlternativeNameBuilder>? sans)
    {
        using var key = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var req = new CertificateRequest($"CN={cn}", key);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(eku)], false));
        if (sans is not null)
        {
            var b = new SubjectAlternativeNameBuilder();
            sans(b);
            req.CertificateExtensions.Add(b.Build());
        }
        using var cert = req.Create(issuer, signer, notBefore, notAfter, Serial());
        return (cert.RawData, key.ExportPkcs8PrivateKey());
    }

    private static byte[] Serial()
    {
        var s = RandomNumberGenerator.GetBytes(16);
        s[0] &= 0x7F;
        if (s[0] == 0) s[0] = 1;
        return s;
    }

    private static string Pem(string label, byte[] der) => PemEncoding.WriteString(label, der) + "\n";

    private static void Write(string dir, string name, string text)
    {
        var p = Path.Combine(dir, name);
        File.WriteAllText(p, text);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(p, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
    }
}
