using System.Globalization;
using System.Text.RegularExpressions;

namespace EdgeAgent;

/// <summary>The options of <c>edge-agent run</c>.</summary>
public sealed record RunOptions(
    string Id, string Spool, string Watch, string Mllp, string Gateway,
    string Ca, string Cert, string Key, string ServerName,
    TimeSpan Poll, PqMode Pq, TimeSpan Settle);

/// <summary>
/// The command line: subcommands run, devcerts and status, with flags in Go
/// style (<c>-name value</c>, <c>-name=value</c>, <c>--name</c>). Every flag also
/// comes from the environment variable EDGE_AGENT_&lt;NAME&gt; ("-" becomes "_");
/// a flag given on the command line wins and an empty variable is ignored.
/// </summary>
public static partial class Cli
{
    public const string Usage = "usage: edge-agent run|devcerts|status [flags]";

    private sealed class Flag
    {
        public required string Name { get; init; }
        public bool IsDuration { get; init; }
        public string Text { get; set; } = "";
        public TimeSpan Duration { get; set; }
        public bool Given { get; set; }

        public void Set(string v)
        {
            if (IsDuration) Duration = ParseDuration(v);
            Text = v;
        }
    }

    private sealed class FlagSet
    {
        private readonly SortedDictionary<string, Flag> flags = new(StringComparer.Ordinal);

        public Flag Str(string name, string def) => flags[name] = new Flag { Name = name, Text = def };

        public Flag Dur(string name, TimeSpan def) =>
            flags[name] = new Flag { Name = name, IsDuration = true, Duration = def, Text = def.ToString() };

        public void Parse(string[] args, Func<string, string?> env)
        {
            for (var i = 0; i < args.Length; i++)
            {
                var a = args[i];
                if (a.Length < 2 || a[0] != '-') break; // Go stops at the first non-flag
                if (a == "--") break;
                var name = a.TrimStart('-');
                string? value = null;
                var eq = name.IndexOf('=');
                if (eq >= 0)
                {
                    value = name[(eq + 1)..];
                    name = name[..eq];
                }
                if (!flags.TryGetValue(name, out var f))
                    throw new FormatException($"flag provided but not defined: -{name}");
                if (value is null)
                {
                    if (i + 1 >= args.Length) throw new FormatException($"flag needs an argument: -{name}");
                    value = args[++i];
                }
                try { f.Set(value); }
                catch (FormatException ex) { throw new FormatException($"invalid value \"{value}\" for flag -{name}: {ex.Message}"); }
                f.Given = true;
            }
            foreach (var f in flags.Values)
            {
                if (f.Given) continue;
                var key = "EDGE_AGENT_" + f.Name.ToUpperInvariant().Replace('-', '_');
                var v = env(key);
                if (string.IsNullOrEmpty(v)) continue;
                try { f.Set(v); }
                catch (FormatException ex) { throw new FormatException($"{key}: {ex.Message}"); }
            }
        }
    }

    [GeneratedRegex(@"^([0-9]*\.?[0-9]*)(ns|us|µs|μs|ms|s|m|h)")]
    private static partial Regex DurationPart();

    /// <summary>Parses a Go duration such as 500ms, 1s, 2m or 1h30m.</summary>
    public static TimeSpan ParseDuration(string s)
    {
        var orig = s;
        FormatException Bad() => new($"time: invalid duration \"{orig}\"");
        if (s.Length == 0) throw Bad();
        var neg = false;
        if (s[0] is '-' or '+')
        {
            neg = s[0] == '-';
            s = s[1..];
        }
        if (s == "0") return TimeSpan.Zero;
        if (s.Length == 0) throw Bad();
        double ticks = 0;
        while (s.Length > 0)
        {
            var m = DurationPart().Match(s);
            if (!m.Success || m.Groups[1].Value is "" or ".") throw Bad();
            var n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            ticks += n * m.Groups[2].Value switch
            {
                "ns" => 0.01,
                "us" or "µs" or "μs" => 10,
                "ms" => TimeSpan.TicksPerMillisecond,
                "s" => TimeSpan.TicksPerSecond,
                "m" => TimeSpan.TicksPerMinute,
                _ => TimeSpan.TicksPerHour,
            };
            s = s[m.Length..];
        }
        if (ticks > long.MaxValue) throw Bad();
        return TimeSpan.FromTicks((long)(neg ? -ticks : ticks));
    }

    /// <summary>Parses and validates the flags of <c>run</c>, with the environment fallback.</summary>
    public static RunOptions ParseRun(string[] args, Func<string, string?> env)
    {
        var fs = new FlagSet();
        var id = fs.Str("id", Environment.MachineName);
        var spool = fs.Str("spool", "");
        var watch = fs.Str("watch", "");
        var mllp = fs.Str("mllp", "");
        var gateway = fs.Str("gateway", "");
        var ca = fs.Str("ca", "");
        var cert = fs.Str("cert", "");
        var key = fs.Str("key", "");
        var serverName = fs.Str("server-name", "gateway");
        var poll = fs.Dur("poll", TimeSpan.FromSeconds(1));
        var pq = fs.Str("pq", "preferred");
        var settle = fs.Dur("settle", TimeSpan.FromSeconds(1));
        fs.Parse(args, env);
        if (spool.Text == "" || gateway.Text == "") throw new FormatException("-spool and -gateway are required");
        if (watch.Text == "" && mllp.Text == "") throw new FormatException("give at least one of -watch and -mllp");
        if (ca.Text == "" || cert.Text == "" || key.Text == "")
            throw new FormatException("-ca, -cert and -key are required (there is no plaintext mode)");
        var mode = PqConfig.Parse(pq.Text);
        return new RunOptions(id.Text, spool.Text, watch.Text, mllp.Text, gateway.Text, ca.Text, cert.Text, key.Text,
            serverName.Text, poll.Duration, mode, settle.Duration);
    }

    /// <summary>
    /// Runs the command line and returns the exit code: 0 on success, 1 on an
    /// error (printed to <paramref name="stderr"/> as "edge-agent: ..."), 2 for
    /// a missing or unknown subcommand. <paramref name="run"/> is the agent
    /// itself; <paramref name="env"/> reads an environment variable.
    /// </summary>
    public static async Task<int> ExecuteAsync(string[] args, Func<string, string?> env, TextWriter stdout, TextWriter stderr,
        Func<RunOptions, Task<int>> run)
    {
        if (args.Length < 1 || args[0] is not ("run" or "devcerts" or "status"))
        {
            stderr.WriteLine(Usage);
            return 2;
        }
        var rest = args[1..];
        try
        {
            switch (args[0])
            {
                case "run":
                    return await run(ParseRun(rest, env)).ConfigureAwait(false);
                case "devcerts":
                {
                    var fs = new FlagSet();
                    var o = fs.Str("out", "");
                    fs.Parse(rest, env);
                    if (o.Text == "") throw new FormatException("-out is required");
                    DevPki.WriteAll(o.Text, DateTimeOffset.UtcNow);
                    return 0;
                }
                default:
                {
                    var fs = new FlagSet();
                    var d = fs.Str("spool", "");
                    fs.Parse(rest, env);
                    if (d.Text == "") throw new FormatException("-spool is required");
                    var (p, r) = Spool.Peek(d.Text);
                    stdout.Write($"pending={p} rejected={r}\n");
                    return 0;
                }
            }
        }
        catch (Exception ex)
        {
            stderr.WriteLine($"edge-agent: {ex.Message}");
            return 1;
        }
    }
}
