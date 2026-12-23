using System.Text;
using LabGateway.Ingest;

namespace EdgeAgent.Tests;

public sealed class ForwardTests : TempDirTest
{
    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    [Theory]
    [InlineData("AA", "AA", false, ForwardAction.Delete)]
    [InlineData("AE", "AE", false, ForwardAction.Reject)]
    [InlineData("AR", "AR", false, ForwardAction.Reject)]
    [InlineData("XX", "XX", false, ForwardAction.Keep)]
    [InlineData("empty code", "", false, ForwardAction.Keep)]
    [InlineData("lower case aa", "aa", false, ForwardAction.Keep)]
    [InlineData("nil reply", null, false, ForwardAction.Keep)]
    [InlineData("error", null, true, ForwardAction.Keep)]
    [InlineData("error with AA reply", "AA", true, ForwardAction.Keep)]
    public void Classify(string name, string? code, bool error, ForwardAction want)
    {
        Assert.NotEmpty(name);
        var reply = code is null ? null : new SubmitReply { Code = code };
        Assert.Equal(want, Forwarder.Classify(reply, error ? new InvalidOperationException("down") : null));
    }

    [Fact]
    public void BackoffDefaults()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(500), Backoff.Default.Base);
        Assert.Equal(TimeSpan.FromSeconds(30), Backoff.Default.Max);
    }

    [Theory]
    [InlineData("attempt 0 jitter 0", 0, 0.0, 250)]
    [InlineData("attempt 0 jitter 1", 0, 1.0, 500)]
    [InlineData("attempt 3 jitter 1", 3, 1.0, 4000)]
    [InlineData("attempt 6 clamps", 6, 1.0, 30000)]
    [InlineData("attempt 100 jitter 0", 100, 0.0, 15000)]
    [InlineData("attempt 100 jitter 0.5", 100, 0.5, 22500)]
    [InlineData("attempt 100 jitter 1", 100, 1.0, 30000)]
    [InlineData("attempt 63", 63, 1.0, 30000)]
    [InlineData("attempt -1", -1, 0.5, 375)]
    [InlineData("jitter below 0 is clamped", 0, -3.0, 250)]
    [InlineData("jitter above 1 is clamped", 0, 5.0, 500)]
    public void BackoffDelay(string name, int attempt, double jitter, int wantMs)
    {
        Assert.NotEmpty(name);
        Assert.Equal(TimeSpan.FromMilliseconds(wantMs), Backoff.Default.Delay(attempt, jitter));
    }

    private sealed class StubSubmitter : IIngestSubmitter
    {
        private readonly object gate = new();
        private readonly Func<int, SubmitRequest, SubmitReply> fn;
        public int Calls { get; private set; }
        public List<SubmitRequest> Got { get; } = new();

        public StubSubmitter(Func<int, SubmitRequest, SubmitReply> fn) => this.fn = fn;

        public Task<SubmitReply> SubmitAsync(SubmitRequest request, CancellationToken ct)
        {
            int n;
            lock (gate)
            {
                n = ++Calls;
                Got.Add(request);
            }
            try { return Task.FromResult(fn(n, request)); }
            catch (Exception e) { return Task.FromException<SubmitReply>(e); }
        }
    }

    [Fact]
    public async Task RunBackoffSequenceAndReset()
    {
        var sp = Spool.Open(NewDir());
        sp.Add(B("MSH|1\r"));
        var bo = new Backoff(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(10));
        const double jitter = 0.25;
        var idle = TimeSpan.FromSeconds(7);

        var client = new StubSubmitter((n, _) =>
            n == 4 ? new SubmitReply { Code = "AA" } : throw new InvalidOperationException("gateway down"));
        using var cts = new CancellationTokenSource();
        var sleeps = new List<TimeSpan>();
        var f = new Forwarder
        {
            Spool = sp, Submitter = client, AgentId = "a", Timeout = TimeSpan.FromSeconds(1), Backoff = bo, Idle = idle,
            Jitter = () => jitter,
            Sleep = (d, ct) =>
            {
                sleeps.Add(d);
                if (d == idle)
                {
                    // a new message arrives while the agent idles; its first try fails
                    sp.Add(B("MSH|2\r"));
                }
                if (sleeps.Count == 5)
                {
                    cts.Cancel();
                    return Task.FromCanceled(cts.Token);
                }
                return Task.CompletedTask;
            },
        };
        await f.RunAsync(cts.Token);
        var want = new[] { bo.Delay(0, jitter), bo.Delay(1, jitter), bo.Delay(2, jitter), idle, bo.Delay(0, jitter) };
        Assert.Equal(want, sleeps);
        Assert.Equal(1, sp.Counts().Pending); // the second message only
    }

    private Forwarder NewForwarder(Spool sp, StubSubmitter stub) => new()
    {
        Spool = sp, Submitter = stub, AgentId = "test-agent", Timeout = TimeSpan.FromSeconds(2),
    };

    [Fact]
    public async Task PassDeliversRequestAndDeletesOnAA()
    {
        var sp = Spool.Open(NewDir());
        var body = B("MSH|^~\\&|A|B|C|D|2026||ORU^R01|MSG1|P|2.5.1\rPID|1\r");
        sp.Add(body);
        var stub = new StubSubmitter((_, _) => new SubmitReply { Code = "AA", ControlId = "C1", Ack = "MSH|ACK\rMSA|AA|C1\r" });
        var sent = await NewForwarder(sp, stub).Pass(CancellationToken.None);
        Assert.Equal(1, sent);
        Assert.Equal(1, stub.Calls);
        Assert.Equal(body, stub.Got[0].Hl7.ToByteArray());
        Assert.Equal("test-agent", stub.Got[0].AgentId);
        Assert.NotEqual("", stub.Got[0].Source);
        Assert.Equal(0, sp.Counts().Pending);
    }

    [Fact]
    public async Task PassGatewayDownThenUp()
    {
        var sp = Spool.Open(NewDir());
        var body = B("MSH|survivor\r");
        sp.Add(body);
        var up = false;
        var stub = new StubSubmitter((_, _) => up ? new SubmitReply { Code = "AA", ControlId = "C1" } : throw new InvalidOperationException("gateway down"));
        var f = NewForwarder(sp, stub);

        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Pass(CancellationToken.None));
        Assert.Equal(1, sp.Counts().Pending);

        up = true;
        var sent = await f.Pass(CancellationToken.None);
        Assert.Equal(1, sent);
        Assert.Equal(0, sp.Counts().Pending);
        Assert.Equal(body, stub.Got[^1].Hl7.ToByteArray());
    }

    [Fact]
    public async Task PassRejectedMovesAsideAndContinues()
    {
        var dir = NewDir();
        var sp = Spool.Open(dir);
        var stub = new StubSubmitter((_, r) => r.Hl7.ToStringUtf8().Contains("BAD")
            ? new SubmitReply { Code = "AE", ControlId = "B", Ack = "MSH|ACK\rMSA|AE|B\r" }
            : new SubmitReply { Code = "AA", ControlId = "G" });
        var bad = sp.Add(B("MSH|BAD\r"));
        sp.Add(B("MSH|GOOD\r"));
        var sent = await NewForwarder(sp, stub).Pass(CancellationToken.None);
        Assert.Equal(1, sent);
        Assert.Equal(2, stub.Calls); // the next message is still sent
        Assert.Equal((0, 1), sp.Counts());
        Assert.Equal("MSH|BAD\r", File.ReadAllText(Path.Combine(dir, "rejected", bad)));
        Assert.Equal("MSH|ACK\rMSA|AE|B\r", File.ReadAllText(Path.Combine(dir, "rejected", bad + ".ack")));
    }

    [Theory]
    [InlineData("XX")]
    [InlineData("")]
    public async Task PassUnknownCodeKept(string code)
    {
        var sp = Spool.Open(NewDir());
        var stub = new StubSubmitter((_, _) => new SubmitReply { Code = code });
        sp.Add(B("MSH|x\r"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => NewForwarder(sp, stub).Pass(CancellationToken.None));
        Assert.Equal((1, 0), sp.Counts());
    }
}
