using System.Net.Security;
using System.Security.Authentication;

namespace EdgeAgent.Tests;

public sealed class TlsClientTests : TempDirTest
{
    private readonly Issued ca = TestCerts.Ca("test-ca");

    private (string ca, string cert, string key) Files(string dir)
    {
        var agent = TestCerts.Leaf("edge-agent", ca, TestCerts.ClientAuth);
        return TestCerts.WriteClient(dir, ca, agent);
    }

    [Fact]
    public void BadInputsAreRefused()
    {
        var dir = NewDir();
        var f = Files(dir);
        var p = (string n) => Path.Combine(dir, n);
        var empty = p("empty.pem");
        File.WriteAllText(empty, "not pem");

        (string name, string ca, string crt, string key, string want)[] bad =
        [
            ("missing CA", p("nope"), f.cert, f.key, "read CA"),
            ("CA without certificate", empty, f.cert, f.key, "CA file has no certificate"),
            ("missing cert", f.ca, p("nope"), f.key, "load client certificate"),
            ("missing key", f.ca, f.cert, p("nope"), "load client certificate"),
            ("cert PEM without certificate", f.ca, empty, f.key, "load client certificate"),
        ];
        foreach (var c in bad)
        {
            var ex = Assert.Throws<InvalidOperationException>(
                () => TlsClient.CreateHandler(c.ca, c.crt, c.key, "gateway", PqMode.Off, new RecordingLogger()));
            Assert.True(ex.Message.StartsWith(c.want, StringComparison.Ordinal), $"{c.name}: {ex.Message}");
        }
    }

    [Fact]
    public void UnknownModeIsRefused()
    {
        var f = Files(NewDir());
        Assert.Throws<ArgumentOutOfRangeException>(
            () => TlsClient.CreateHandler(f.ca, f.cert, f.key, "gateway", (PqMode)42, new RecordingLogger()));
    }

    [Theory]
    [InlineData(PqMode.Off, SslProtocols.Tls12 | SslProtocols.Tls13)]
    [InlineData(PqMode.Preferred, SslProtocols.Tls13)]
    [InlineData(PqMode.Required, SslProtocols.Tls13)]
    public void HandlerFields(PqMode mode, SslProtocols want)
    {
        var f = Files(NewDir());
        using var h = TlsClient.CreateHandler(f.ca, f.cert, f.key, "localhost", mode, new RecordingLogger());
        Assert.Equal("localhost", h.SslOptions.TargetHost);
        Assert.Equal(want, h.SslOptions.EnabledSslProtocols);
        Assert.Single(h.SslOptions.ClientCertificates!);
        Assert.NotNull(h.SslOptions.RemoteCertificateValidationCallback);
    }

    [Fact]
    public void ChannelTargetsTheGateway()
    {
        var f = Files(NewDir());
        using var ch = TlsClient.CreateChannel("gateway:5001", f.ca, f.cert, f.key, "gateway", PqMode.Preferred, new RecordingLogger());
        Assert.Equal("gateway:5001", ch.Target);
    }

    // The validation callback, called as the TLS stack calls it.
    private bool Validate(Issued server, SslPolicyErrors errors = SslPolicyErrors.RemoteCertificateChainErrors, RecordingLogger? log = null)
    {
        var f = Files(NewDir());
        using var h = TlsClient.CreateHandler(f.ca, f.cert, f.key, "localhost", PqMode.Preferred, log ?? new RecordingLogger());
        return h.SslOptions.RemoteCertificateValidationCallback!(this, TestCerts.PublicOnly(server), null, errors);
    }

    [Fact]
    public void CallbackAcceptsAServerCertificateFromTheCa()
    {
        var log = new RecordingLogger();
        Assert.True(Validate(TestCerts.Leaf("gateway", ca, TestCerts.ServerAuth, "localhost"), log: log));
        Assert.Single(log.Lines, l => l.Contains("tls handshake pq=preferred groups_offered="));
    }

    [Fact]
    public void CallbackRefusesACertificateFromAnotherCa()
    {
        var rogue = TestCerts.Ca("rogue-ca");
        var log = new RecordingLogger();
        Assert.False(Validate(TestCerts.Leaf("gateway", rogue, TestCerts.ServerAuth, "localhost"), log: log));
        Assert.Empty(log.Lines);
    }

    [Fact]
    public void CallbackRefusesACertificateWithoutServerAuth()
    {
        Assert.False(Validate(TestCerts.Leaf("gateway", ca, TestCerts.ClientAuth, "localhost")));
    }

    [Fact]
    public void CallbackRefusesANameMismatch()
    {
        var good = TestCerts.Leaf("gateway", ca, TestCerts.ServerAuth, "localhost");
        Assert.False(Validate(good, SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateChainErrors));
    }

    [Fact]
    public void CallbackRefusesAMissingCertificate()
    {
        var f = Files(NewDir());
        using var h = TlsClient.CreateHandler(f.ca, f.cert, f.key, "localhost", PqMode.Preferred, new RecordingLogger());
        var cb = h.SslOptions.RemoteCertificateValidationCallback!;
        Assert.False(cb(this, null, null, SslPolicyErrors.RemoteCertificateNotAvailable));
        Assert.False(cb(this, TestCerts.PublicOnly(TestCerts.Leaf("gateway", ca, TestCerts.ServerAuth, "localhost")), null,
            SslPolicyErrors.RemoteCertificateNotAvailable));
    }

    [Fact]
    public void CallbackDoesNotTrustTheSystemStore()
    {
        // A certificate that chains to a CA the file does not hold is refused, whatever the machine trusts.
        var other = TestCerts.Ca("other-ca");
        Assert.False(Validate(TestCerts.Leaf("gateway", other, TestCerts.ServerAuth, "localhost")));
    }
}
