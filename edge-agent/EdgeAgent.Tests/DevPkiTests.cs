using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace EdgeAgent.Tests;

public sealed class DevPkiTests : TempDirTest
{
    private const string MlDsa65 = "2.16.840.1.101.3.4.3.18";
    private const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    private string Write()
    {
        var dir = Path.Combine(NewDir(), "certs"); // a directory that does not exist yet
        DevPki.WriteAll(dir, DateTimeOffset.UtcNow);
        return dir;
    }

    private static X509Certificate2 Load(string dir, string name) => X509Certificate2.CreateFromPem(File.ReadAllText(Path.Combine(dir, name + ".crt")));

    private static List<string> Ekus(X509Certificate2 c) =>
        c.Extensions.OfType<X509EnhancedKeyUsageExtension>().SelectMany(e => e.EnhancedKeyUsages.Cast<Oid>()).Select(o => o.Value!).ToList();

    private static bool Chains(X509Certificate2 leaf, X509Certificate2 root, string eku)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(eku));
        return chain.Build(leaf);
    }

    [MlDsaFact]
    public void WritesSixFiles()
    {
        var dir = Write();
        foreach (var n in new[] { "ca.crt", "ca.key", "gateway.crt", "gateway.key", "agent.crt", "agent.key" })
            Assert.True(File.Exists(Path.Combine(dir, n)), n);
        foreach (var n in new[] { "ca", "gateway", "agent" })
        {
            var key = File.ReadAllText(Path.Combine(dir, n + ".key"));
            Assert.True(PemEncoding.TryFind(key, out var f));
            Assert.Equal("PRIVATE KEY", key[f.Label].ToString());
        }
    }

    [MlDsaFact]
    public void ModesOnUnix()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Write();
        Assert.Equal((UnixFileMode)0b111_101_101, File.GetUnixFileMode(dir));
        foreach (var n in new[] { "ca.crt", "ca.key", "gateway.crt", "gateway.key", "agent.crt", "agent.key" })
            Assert.Equal((UnixFileMode)0b110_100_100, File.GetUnixFileMode(Path.Combine(dir, n)));
    }

    [MlDsaFact]
    public void CaIsSelfSignedWithGoValues()
    {
        var ca = Load(Write(), "ca");
        Assert.Equal("CN=portfolio dev CA", ca.Subject);
        Assert.Equal(ca.Subject, ca.Issuer);
        var bc = ca.Extensions.OfType<X509BasicConstraintsExtension>().Single();
        Assert.True(bc.CertificateAuthority);
        Assert.True(bc.Critical);
        Assert.False(bc.HasPathLengthConstraint);
        var ku = ca.Extensions.OfType<X509KeyUsageExtension>().Single();
        Assert.Equal(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, ku.KeyUsages);
    }

    [MlDsaFact]
    public void GatewayLeafIsServerOnlyWithSans()
    {
        var gw = Load(Write(), "gateway");
        Assert.Equal("CN=gateway", gw.Subject);
        Assert.Equal([ServerAuth], Ekus(gw));
        Assert.Equal(X509KeyUsageFlags.DigitalSignature, gw.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages);
        var san = gw.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Equal(["gateway", "localhost"], san.EnumerateDnsNames().OrderBy(s => s, StringComparer.Ordinal).ToList());
        Assert.Equal([IPAddress.Parse("127.0.0.1")], san.EnumerateIPAddresses().ToList());
    }

    [MlDsaFact]
    public void AgentLeafIsClientOnlyWithoutSans()
    {
        var ag = Load(Write(), "agent");
        Assert.Equal("CN=edge-agent", ag.Subject);
        Assert.Equal([ClientAuth], Ekus(ag));
        Assert.Equal(X509KeyUsageFlags.DigitalSignature, ag.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages);
        Assert.Empty(ag.Extensions.OfType<X509SubjectAlternativeNameExtension>());
    }

    [MlDsaFact]
    public void ValidityAndSerial()
    {
        var before = DateTimeOffset.UtcNow;
        var dir = Write();
        foreach (var n in new[] { "ca", "gateway", "agent" })
        {
            var c = Load(dir, n);
            Assert.InRange((before.AddHours(-1) - c.NotBefore.ToUniversalTime()).TotalSeconds, -5, 5);
            Assert.Equal(TimeSpan.FromDays(365), c.NotAfter - c.NotBefore);
            var serial = c.SerialNumberBytes.ToArray();
            Assert.True(serial.Length is >= 15 and <= 16, $"{n}: serial length {serial.Length}");
            Assert.True(serial[0] < 0x80, $"{n}: serial is negative");
        }
    }

    [MlDsaFact]
    public void EveryKeyAndEverySignatureIsMlDsa65AndTheChainVerifies()
    {
        var dir = Write();
        var ca = Load(dir, "ca");
        foreach (var n in new[] { "ca", "gateway", "agent" })
        {
            var c = Load(dir, n);
            Assert.Equal(MlDsa65, c.SignatureAlgorithm.Value);
            Assert.Equal(MlDsa65, c.PublicKey.Oid.Value);
        }
        Assert.True(Chains(Load(dir, "gateway"), ca, ServerAuth), "gateway does not chain to the CA");
        Assert.True(Chains(Load(dir, "agent"), ca, ClientAuth), "agent does not chain to the CA");
    }

    [MlDsaFact]
    public void KeysMatchTheirCertificates()
    {
        var dir = Write();
        foreach (var n in new[] { "gateway", "agent" })
        {
            using var c = X509Certificate2.CreateFromPemFile(Path.Combine(dir, n + ".crt"), Path.Combine(dir, n + ".key"));
            Assert.True(c.HasPrivateKey);
            using var key = c.GetMLDsaPrivateKey();
            Assert.NotNull(key);
        }
    }

    [MlDsaFact]
    public void OtherCaDoesNotVerify()
    {
        var a = Write();
        var b = Write();
        Assert.True(Chains(Load(a, "agent"), Load(a, "ca"), ClientAuth));
        Assert.True(Chains(Load(b, "gateway"), Load(b, "ca"), ServerAuth));
        Assert.False(Chains(Load(b, "agent"), Load(a, "ca"), ClientAuth));
        Assert.False(Chains(Load(b, "gateway"), Load(a, "ca"), ServerAuth));
    }
}
