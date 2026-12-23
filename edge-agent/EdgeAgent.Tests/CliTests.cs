namespace EdgeAgent.Tests;

public sealed class CliTests : TempDirTest
{
    private sealed record Result(int Code, string Out, string Err, RunOptions? Run);

    private static async Task<Result> Exec(string[] args, Dictionary<string, string>? env = null)
    {
        env ??= new();
        RunOptions? got = null;
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Cli.ExecuteAsync(args, k => env.GetValueOrDefault(k), o, e, r => { got = r; return Task.FromResult(0); });
        return new Result(code, o.ToString(), e.ToString(), got);
    }

    private static readonly string[] Required =
        ["run", "-spool", "/s", "-gateway", "g:1", "-watch", "/w", "-ca", "ca", "-cert", "c", "-key", "k"];

    private static Dictionary<string, string> RequiredEnv() => new()
    {
        ["EDGE_AGENT_SPOOL"] = "/s", ["EDGE_AGENT_GATEWAY"] = "g:1", ["EDGE_AGENT_WATCH"] = "/w",
        ["EDGE_AGENT_CA"] = "ca", ["EDGE_AGENT_CERT"] = "c", ["EDGE_AGENT_KEY"] = "k",
    };

    [Fact]
    public async Task DefaultsAsInGo()
    {
        var r = await Exec(Required);
        Assert.Equal(0, r.Code);
        var o = r.Run!;
        Assert.Equal(Environment.MachineName, o.Id);
        Assert.Equal("gateway", o.ServerName);
        Assert.Equal(TimeSpan.FromSeconds(1), o.Poll);
        Assert.Equal(TimeSpan.FromSeconds(1), o.Settle);
        Assert.Equal(PqMode.Preferred, o.Pq);
        Assert.Equal("", o.Mllp);
    }

    [Theory]
    [InlineData("-spool", "x", "-spool", "x")]
    [InlineData("-spool=x", null, "-spool", "x")]
    [InlineData("--spool", "x", "-spool", "x")]
    [InlineData("--spool=x", null, "-spool", "x")]
    public async Task FlagForms(string a, string? b, string _, string want)
    {
        var args = new List<string> { "run", "-gateway", "g:1", "-watch", "/w", "-ca", "ca", "-cert", "c", "-key", "k", a };
        if (b is not null) args.Add(b);
        var r = await Exec(args.ToArray());
        Assert.Equal(0, r.Code);
        Assert.Equal(want, r.Run!.Spool);
    }

    [Fact]
    public async Task EnvFallback()
    {
        var env = RequiredEnv();
        env["EDGE_AGENT_ID"] = "from-env";
        env["EDGE_AGENT_SERVER_NAME"] = "gw.example";
        env["EDGE_AGENT_POLL"] = "500ms";
        env["EDGE_AGENT_SETTLE"] = "2m";
        env["EDGE_AGENT_PQ"] = "required";
        env["EDGE_AGENT_MLLP"] = ":2575";
        var r = await Exec(["run"], env);
        Assert.Equal(0, r.Code);
        var o = r.Run!;
        Assert.Equal(new RunOptions("from-env", "/s", "/w", ":2575", "g:1", "ca", "c", "k", "gw.example",
            TimeSpan.FromMilliseconds(500), PqMode.Required, TimeSpan.FromMinutes(2)), o);
    }

    [Fact]
    public async Task CommandLineWinsOverEnv()
    {
        var env = RequiredEnv();
        env["EDGE_AGENT_PQ"] = "required";
        env["EDGE_AGENT_POLL"] = "5s";
        var r = await Exec(["run", "-pq", "off", "-poll", "2s"], env);
        Assert.Equal(0, r.Code);
        Assert.Equal(PqMode.Off, r.Run!.Pq);
        Assert.Equal(TimeSpan.FromSeconds(2), r.Run.Poll);
    }

    [Fact]
    public async Task EmptyEnvIsIgnored()
    {
        var env = RequiredEnv();
        env["EDGE_AGENT_PQ"] = "";
        env["EDGE_AGENT_POLL"] = "";
        env["EDGE_AGENT_SERVER_NAME"] = "";
        var r = await Exec(["run"], env);
        Assert.Equal(0, r.Code);
        Assert.Equal(PqMode.Preferred, r.Run!.Pq);
        Assert.Equal(TimeSpan.FromSeconds(1), r.Run.Poll);
        Assert.Equal("gateway", r.Run.ServerName);
    }

    [Fact]
    public async Task BadEnvDurationNamesTheKey()
    {
        var env = RequiredEnv();
        env["EDGE_AGENT_POLL"] = "soon";
        var r = await Exec(["run"], env);
        Assert.Equal(1, r.Code);
        Assert.Contains("edge-agent: EDGE_AGENT_POLL:", r.Err);
        Assert.Null(r.Run);
    }

    [Fact]
    public async Task BadFlagDurationNamesTheFlag()
    {
        var r = await Exec([.. Required, "-poll", "1x"]);
        Assert.Equal(1, r.Code);
        Assert.Contains("invalid value \"1x\" for flag -poll", r.Err);
    }

    [Theory]
    [InlineData("500ms", 500)]
    [InlineData("1s", 1000)]
    [InlineData("2m", 120000)]
    [InlineData("1h30m", 5400000)]
    [InlineData("1.5s", 1500)]
    [InlineData("250us", 0)]
    [InlineData("0", 0)]
    public void DurationForms(string s, double ms)
    {
        var d = Cli.ParseDuration(s);
        Assert.Equal(ms, Math.Floor(d.TotalMilliseconds));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("s")]
    [InlineData(".s")]
    [InlineData("1x")]
    [InlineData("1s2")]
    public void DurationRejects(string s) => Assert.Throws<FormatException>(() => Cli.ParseDuration(s));

    [Fact]
    public async Task ValidationErrors()
    {
        var cases = new (string[] args, string want)[]
        {
            (["run", "-watch", "/w", "-ca", "a", "-cert", "b", "-key", "c"], "-spool and -gateway are required"),
            (["run", "-spool", "/s", "-ca", "a", "-cert", "b", "-key", "c", "-watch", "/w"], "-spool and -gateway are required"),
            (["run", "-spool", "/s", "-gateway", "g:1", "-ca", "a", "-cert", "b", "-key", "c"], "give at least one of -watch and -mllp"),
            (["run", "-spool", "/s", "-gateway", "g:1", "-watch", "/w", "-cert", "b", "-key", "c"], "-ca, -cert and -key are required (there is no plaintext mode)"),
            (["run", "-spool", "/s", "-gateway", "g:1", "-watch", "/w", "-ca", "a", "-key", "c"], "-ca, -cert and -key are required (there is no plaintext mode)"),
            (["run", "-spool", "/s", "-gateway", "g:1", "-watch", "/w", "-ca", "a", "-cert", "b"], "-ca, -cert and -key are required (there is no plaintext mode)"),
            ([.. Required, "-pq", "x"], "invalid post-quantum mode \"x\": want required, preferred or off"),
        };
        foreach (var (args, want) in cases)
        {
            var r = await Exec(args);
            Assert.Equal(1, r.Code);
            Assert.Equal($"edge-agent: {want}{Environment.NewLine}", r.Err);
            Assert.Null(r.Run);
        }
    }

    [Fact]
    public async Task MllpAloneIsEnough()
    {
        var r = await Exec(["run", "-spool", "/s", "-gateway", "g:1", "-mllp", ":2575", "-ca", "a", "-cert", "b", "-key", "c"]);
        Assert.Equal(0, r.Code);
        Assert.Equal(":2575", r.Run!.Mllp);
    }

    [Fact]
    public async Task NoSubcommandOrAnUnknownOnePrintsUsage()
    {
        foreach (var args in new[] { Array.Empty<string>(), ["serve"], ["-spool", "x"] })
        {
            var r = await Exec(args);
            Assert.Equal(2, r.Code);
            Assert.Contains("usage: edge-agent run|devcerts|status [flags]", r.Err);
        }
    }

    [Fact]
    public async Task UnknownFlagIsAnError()
    {
        var r = await Exec(["status", "-nope", "1"]);
        Assert.Equal(1, r.Code);
        Assert.Contains("flag provided but not defined: -nope", r.Err);
    }

    [Fact]
    public async Task StatusPrintsCounts()
    {
        var dir = NewDir();
        var sp = Spool.Open(dir);
        sp.Add("MSH|x\r"u8.ToArray());
        var r = await Exec(["status", "-spool", dir]);
        Assert.Equal(0, r.Code);
        Assert.Equal("pending=1 rejected=0\n", r.Out);
        var viaEnv = await Exec(["status"], new() { ["EDGE_AGENT_SPOOL"] = dir });
        Assert.Equal("pending=1 rejected=0\n", viaEnv.Out);
    }

    [Fact]
    public async Task StatusNeedsSpool()
    {
        var r = await Exec(["status"]);
        Assert.Equal(1, r.Code);
        Assert.Equal($"edge-agent: -spool is required{Environment.NewLine}", r.Err);
    }

    [Fact]
    public async Task DevcertsNeedsOut()
    {
        var r = await Exec(["devcerts"]);
        Assert.Equal(1, r.Code);
        Assert.Equal($"edge-agent: -out is required{Environment.NewLine}", r.Err);
    }

    [Fact]
    public async Task DevcertsHasNoAlgFlag()
    {
        var r = await Exec(["devcerts", "-out", NewDir(), "-alg", "ecdsa-p256"]);
        Assert.Equal(1, r.Code);
        Assert.Contains("flag provided but not defined: -alg", r.Err);
    }

    [MlDsaFact]
    public async Task DevcertsWritesTheChain()
    {
        var dir = Path.Combine(NewDir(), "c");
        var r = await Exec(["devcerts", "-out", dir]);
        Assert.Equal(0, r.Code);
        Assert.True(File.Exists(Path.Combine(dir, "agent.key")));
    }
}
