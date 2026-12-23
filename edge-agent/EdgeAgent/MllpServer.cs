using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EdgeAgent;

/// <summary>
/// The MLLP listener. Each frame is spooled first and only then answered AA; if
/// the spool fails the answer is AE and the instrument resends.
/// </summary>
public static class MllpServer
{
    /// <summary>
    /// Accepts connections on a started listener until cancelled. Cancellation
    /// closes the listener and every open connection and waits for the handlers.
    /// </summary>
    public static async Task ServeAsync(TcpListener listener, Spool spool, ILogger? log, CancellationToken ct,
        Func<DateTimeOffset>? clock = null)
    {
        log ??= NullLogger.Instance;
        var conns = new HashSet<TcpClient>();
        var handlers = new List<Task>();
        var gate = new object();

        void CloseAll()
        {
            try { listener.Stop(); } catch (SocketException) { }
            lock (gate)
            {
                foreach (var c in conns)
                {
                    try { c.Close(); } catch (Exception) { }
                }
            }
        }

        using var registration = ct.Register(CloseAll);
        while (true)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException)
            {
                if (!ct.IsCancellationRequested) log.LogError(ex, "mllp accept failed");
                break;
            }
            lock (gate)
            {
                conns.Add(client);
                handlers.RemoveAll(t => t.IsCompleted);
                // One dedicated thread per connection: Handle blocks in a read, and idle
                // connections must not occupy thread-pool threads.
                handlers.Add(Task.Factory.StartNew(() =>
                {
                    try
                    {
                        Handle(client.GetStream(), spool, log, ct, clock, client.Client.RemoteEndPoint?.ToString());
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
                    {
                        // closed before the first read
                    }
                    finally
                    {
                        lock (gate) conns.Remove(client);
                        client.Dispose();
                    }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            }
            // A connection accepted just as cancellation fired may have missed CloseAll.
            if (ct.IsCancellationRequested) CloseAll();
        }
        Task[] pending;
        lock (gate) pending = handlers.ToArray();
        await Task.WhenAll(pending).ConfigureAwait(false);
    }

    /// <summary>Serves one connection until it ends or fails; the caller closes it.</summary>
    public static void Handle(Stream stream, Spool spool, ILogger? log, CancellationToken ct,
        Func<DateTimeOffset>? clock = null, string? remote = null)
        => Handle(stream, spool.Add, log, ct, clock, remote);

    /// <summary>As above, storing each message with <paramref name="add"/>; any exception from it is answered AE.</summary>
    public static void Handle(Stream stream, Func<byte[], string> add, ILogger? log, CancellationToken ct,
        Func<DateTimeOffset>? clock = null, string? remote = null)
    {
        log ??= NullLogger.Instance;
        var reader = new BufferedStream(stream, 8192);
        while (true)
        {
            byte[]? msg;
            try
            {
                msg = Mllp.ReadFrame(reader, Mllp.MaxFrame);
            }
            catch (Exception ex) when (ex is FormatException or IOException or ObjectDisposedException)
            {
                if (!ct.IsCancellationRequested) log.LogWarning(ex, "mllp frame error from {Remote}", remote);
                return;
            }
            if (msg is null) return;
            var code = "AA";
            try
            {
                var name = add(msg);
                log.LogInformation("mllp spooled {Entry} ({Bytes} bytes)", name, msg.Length);
            }
            catch (Exception ex)
            {
                code = "AE";
                log.LogError(ex, "mllp spool failed");
            }
            try
            {
                var ack = Mllp.Ack(msg, code, clock);
                stream.Write(ack, 0, ack.Length);
                stream.Flush();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                if (!ct.IsCancellationRequested) log.LogWarning(ex, "mllp ack write failed");
                return;
            }
        }
    }
}
