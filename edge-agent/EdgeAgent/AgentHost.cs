using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using IngestClient = LabGateway.Ingest.Ingest.IngestClient;

namespace EdgeAgent;

/// <summary>The drop-folder watcher as a hosted service.</summary>
public sealed class WatcherService(Watcher watcher, TimeSpan poll) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => watcher.RunAsync(stoppingToken, poll);
}

/// <summary>The MLLP listener as a hosted service; it serves on a listener that is already started.</summary>
public sealed class MllpService(TcpListener listener, Spool spool, ILogger log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        MllpServer.ServeAsync(listener, spool, log, stoppingToken);
}

/// <summary>The forwarder as a hosted service.</summary>
public sealed class ForwarderService(Forwarder forwarder) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => forwarder.RunAsync(stoppingToken);
}

/// <summary>Runs the agent: the watcher, the MLLP listener and the forwarder under a Generic Host.</summary>
public static class AgentHost
{
    // One line per log message.
    private static void ConsoleFormat(Microsoft.Extensions.Logging.Console.SimpleConsoleFormatterOptions c)
    {
        c.SingleLine = true;
        c.UseUtcTimestamp = true;
        c.TimestampFormat = "yyyy-MM-ddTHH:mm:ssZ ";
    }

    /// <summary>Runs until SIGTERM or Ctrl-C and returns the exit code.</summary>
    public static async Task<int> RunAsync(RunOptions o)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = null });
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(ConsoleFormat);

        using var factory = LoggerFactory.Create(b => b.AddSimpleConsole(ConsoleFormat));
        var log = factory.CreateLogger("edge-agent");

        var spool = Spool.Open(o.Spool);
        using var channel = TlsClient.CreateChannel(o.Gateway, o.Ca, o.Cert, o.Key, o.ServerName, o.Pq, log);
        TcpListener? listener = null;
        try
        {
            if (o.Watch != "") Directory.CreateDirectory(o.Watch);
            if (o.Mllp != "")
            {
                listener = Listen(o.Mllp);
                listener.Start();
            }

            var forwarder = new Forwarder
            {
                Spool = spool,
                Submitter = new GrpcIngestSubmitter(new IngestClient(channel), TimeSpan.FromSeconds(15)),
                AgentId = o.Id,
                Timeout = TimeSpan.FromSeconds(15),
                Backoff = Backoff.Default,
                Jitter = Random.Shared.NextDouble,
                Idle = TimeSpan.FromSeconds(1),
                Log = log,
            };
            if (o.Watch != "")
            {
                var watcher = new Watcher { Dir = o.Watch, Spool = spool, Settle = o.Settle, Log = log };
                builder.Services.AddHostedService(_ => new WatcherService(watcher, o.Poll));
            }
            if (listener is not null)
            {
                var l = listener;
                builder.Services.AddHostedService(_ => new MllpService(l, spool, log));
            }
            builder.Services.AddHostedService(_ => new ForwarderService(forwarder));

            using var host = builder.Build();
            log.LogInformation("edge-agent started id={Id} gateway={Gateway} watch={Watch} mllp={Mllp} pq={Pq}",
                o.Id, o.Gateway, o.Watch, o.Mllp, PqConfig.Name(o.Pq));
            await host.RunAsync().ConfigureAwait(false);
            log.LogInformation("edge-agent stopped");
            return 0;
        }
        finally
        {
            try { listener?.Stop(); } catch (SocketException) { }
        }
    }

    /// <summary>A listener for ":2575" (every interface) or "host:port".</summary>
    public static TcpListener Listen(string addr)
    {
        var i = addr.LastIndexOf(':');
        if (i < 0 || !int.TryParse(addr[(i + 1)..], out var port) || port < 0 || port > 65535)
            throw new FormatException($"invalid -mllp address \"{addr}\": want host:port or :port");
        var host = addr[..i];
        if (host == "") return TcpListener.Create(port);
        var ip = IPAddress.TryParse(host.Trim('[', ']'), out var parsed) ? parsed : Dns.GetHostAddresses(host)[0];
        return new TcpListener(ip, port);
    }
}
