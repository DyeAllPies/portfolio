using System.Net;
using System.Net.Sockets;
using System.Text;

namespace EdgeAgent.Tests;

public sealed class MllpTests : TempDirTest
{
    private const string Sample = "MSH|^~\\&|SYNTHLAB|SYNTH-HOSP|LABGATEWAY|DEMO|20261130143000-0300||ORU^R01^ORU_R01|MSG00001|P|2.5.1^MPID\rPID|1||SYN000123\r";

    private static byte[] Latin1(string s) => Encoding.Latin1.GetBytes(s);

    private static string Frame(string s) => "\u000B" + s + "\u001C\r";

    private static DateTimeOffset FixedClock() => new(2026, 11, 30, 17, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("ok", "\u000Babc\u001C\r", 100, "ok:abc")]
    [InlineData("keeps CRs", "\u000Ba\rb\r\u001C\r", 100, "ok:a\rb\r")]
    [InlineData("empty payload", "\u000B\u001C\r", 100, "ok:")]
    [InlineData("exactly max", "\u000Babcd\u001C\r", 4, "ok:abcd")]
    [InlineData("over max", "\u000Babcde\u001C\r", 4, "error")]
    [InlineData("no start byte", "abc\u001C\r", 100, "error")]
    [InlineData("empty input", "", 100, "eof")]
    [InlineData("EOF inside frame", "\u000Babc", 100, "unexpected-eof")]
    [InlineData("EOF after end byte", "\u000Babc\u001C", 100, "unexpected-eof")]
    [InlineData("bad terminator", "\u000Babc\u001CX", 100, "error")]
    public void ReadFrame(string name, string input, int max, string expect)
    {
        Assert.NotEmpty(name);
        var r = new MemoryStream(Latin1(input));
        if (expect.StartsWith("ok:", StringComparison.Ordinal))
        {
            Assert.Equal(expect[3..], Encoding.Latin1.GetString(Mllp.ReadFrame(r, max)!));
        }
        else if (expect == "eof")
        {
            Assert.Null(Mllp.ReadFrame(r, max));
        }
        else if (expect == "unexpected-eof")
        {
            Assert.Throws<EndOfStreamException>(() => Mllp.ReadFrame(r, max));
        }
        else
        {
            Assert.Throws<FormatException>(() => Mllp.ReadFrame(r, max));
        }
    }

    [Fact]
    public void ReadFrameTwoInARow()
    {
        var r = new MemoryStream(Latin1(Frame("one") + Frame("two")));
        var a = Mllp.ReadFrame(r, 10);
        var b = Mllp.ReadFrame(r, 10);
        Assert.Equal("one", Encoding.Latin1.GetString(a!));
        Assert.Equal("two", Encoding.Latin1.GetString(b!));
        Assert.Null(Mllp.ReadFrame(r, 10));
    }

    [Theory]
    [InlineData("sample", Sample, "AA",
        "MSH|^~\\&|LABGATEWAY|DEMO|SYNTHLAB|SYNTH-HOSP|20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AA|MSG00001\r")]
    [InlineData("ORM event", "MSH|^~\\&|A|B|C|D|2026||ORM^O01|X9|P|2.3\rPID|1\r", "AE",
        "MSH|^~\\&|C|D|A|B|20261130173000||ACK^O01^ACK|ACK20261130173000|P|2.3\rMSA|AE|X9\r")]
    [InlineData("no MSH-10", "MSH|^~\\&|A|B|C|D|2026||ORU^R01\r", "AA",
        "MSH|^~\\&|C|D|A|B|20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AA|\r")]
    [InlineData("garbage", "hello world", "AE",
        "MSH|^~\\&|||||20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AE|\r")]
    [InlineData("empty", "", "AE",
        "MSH|^~\\&|||||20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AE|\r")]
    [InlineData("MSH-9 without event", "MSH|^~\\&|A|B|C|D|2026||ORU|Z1|P\r", "AA",
        "MSH|^~\\&|C|D|A|B|20261130173000||ACK^R01^ACK|ACK20261130173000|P|2.5.1\rMSA|AA|Z1\r")]
    public void Ack(string name, string msg, string code, string want)
    {
        Assert.NotEmpty(name);
        var got = Mllp.Ack(Latin1(msg), code, FixedClock);
        Assert.Equal(0x0B, got[0]);
        Assert.Equal(0x1C, got[^2]);
        Assert.Equal(0x0D, got[^1]);
        var body = Encoding.Latin1.GetString(got, 1, got.Length - 3);
        Assert.Equal(want, body);
        Assert.EndsWith("\r", body);
    }

    private static (TcpClient Client, TcpClient Server) ConnectedPair()
    {
        var ln = new TcpListener(IPAddress.Loopback, 0);
        ln.Start();
        try
        {
            var client = new TcpClient();
            client.Connect((IPEndPoint)ln.LocalEndpoint);
            var server = ln.AcceptTcpClient();
            client.ReceiveTimeout = 5000;
            return (client, server);
        }
        finally
        {
            ln.Stop();
        }
    }

    private static string ReadAck(Stream s)
    {
        var b = Mllp.ReadFrame(new BufferedStream(s), Mllp.MaxFrame);
        Assert.NotNull(b);
        return Encoding.Latin1.GetString(b!);
    }

    [Fact]
    public async Task HandleStoresThenAcksAA()
    {
        var sp = Spool.Open(NewDir());
        var (cli, srv) = ConnectedPair();
        using var _c = cli;
        using var _s = srv;
        var done = Task.Run(() => MllpServer.Handle(srv.GetStream(), sp, null, CancellationToken.None));

        var frame = Latin1(Frame(Sample));
        cli.GetStream().Write(frame, 0, frame.Length);
        var ack = ReadAck(cli.GetStream());
        Assert.Contains("MSA|AA|MSG00001\r", ack);
        var names = sp.Pending();
        Assert.Single(names);
        Assert.Equal(Sample, Encoding.Latin1.GetString(sp.Read(names[0])));
        cli.Close();
        await done.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task HandleSpoolFailureAcksAE()
    {
        var dir = NewDir();
        var sp = Spool.Open(dir);
        Directory.Delete(Path.Combine(dir, "tmp"), true);
        Directory.Delete(Path.Combine(dir, "pending"), true);
        var (cli, srv) = ConnectedPair();
        using var _c = cli;
        using var _s = srv;
        var done = Task.Run(() => MllpServer.Handle(srv.GetStream(), sp, null, CancellationToken.None));

        var frame = Latin1(Frame(Sample));
        cli.GetStream().Write(frame, 0, frame.Length);
        var ack = ReadAck(cli.GetStream());
        Assert.Contains("MSA|AE|MSG00001\r", ack);
        Assert.Equal(0, Spool.Peek(dir).Pending);
        cli.Close();
        await done.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task HandleAnyAddExceptionAcksAE()
    {
        var (cli, srv) = ConnectedPair();
        using var _c = cli;
        using var _s = srv;
        var done = Task.Run(() => MllpServer.Handle(srv.GetStream(),
            _ => throw new NotSupportedException("boom"), null, CancellationToken.None));

        var frame = Latin1(Frame(Sample));
        cli.GetStream().Write(frame, 0, frame.Length);
        Assert.Contains("MSA|AE|MSG00001\r", ReadAck(cli.GetStream()));
        cli.Close();
        await done.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ServeWithManyIdleConnectionsStillAcks()
    {
        var sp = Spool.Open(NewDir());
        var ln = new TcpListener(IPAddress.Loopback, 0);
        ln.Start();
        using var cts = new CancellationTokenSource();
        var serve = MllpServer.ServeAsync(ln, sp, null, cts.Token);

        var idle = new List<TcpClient>();
        try
        {
            for (var i = 0; i < Environment.ProcessorCount * 3 + 16; i++)
            {
                var c = new TcpClient();
                c.Connect((IPEndPoint)ln.LocalEndpoint);
                idle.Add(c);
            }
            using var live = new TcpClient();
            live.Connect((IPEndPoint)ln.LocalEndpoint);
            live.ReceiveTimeout = 10000;
            var frame = Latin1(Frame(Sample));
            var started = DateTime.UtcNow;
            live.GetStream().Write(frame, 0, frame.Length);
            Assert.Contains("MSA|AA|", ReadAck(live.GetStream()));
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5), "ACK stalled behind idle connections");
        }
        finally
        {
            cts.Cancel();
            foreach (var c in idle) c.Dispose();
        }
        await serve.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task ServeOverTCP()
    {
        var sp = Spool.Open(NewDir());
        var ln = new TcpListener(IPAddress.Loopback, 0);
        ln.Start();
        using var cts = new CancellationTokenSource();
        var serve = MllpServer.ServeAsync(ln, sp, null, cts.Token);

        using var c = new TcpClient();
        c.Connect((IPEndPoint)ln.LocalEndpoint);
        c.ReceiveTimeout = 5000;
        var frame = Latin1(Frame(Sample));
        c.GetStream().Write(frame, 0, frame.Length);
        Assert.Contains("MSA|AA|", ReadAck(c.GetStream()));
        cts.Cancel();
        await serve.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, sp.Counts().Pending);
    }
}
