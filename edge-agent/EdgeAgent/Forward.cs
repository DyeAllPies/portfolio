using System.Runtime.ExceptionServices;
using Grpc.Core;
using LabGateway.Ingest;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EdgeAgent;

/// <summary>What to do with a spooled message after a submit.</summary>
public enum ForwardAction
{
    /// <summary>Leave the message pending.</summary>
    Keep,
    /// <summary>Remove it: the gateway stored it.</summary>
    Delete,
    /// <summary>Move it to rejected/: the gateway refused its content.</summary>
    Reject,
}

/// <summary>A capped exponential delay with jitter.</summary>
public readonly record struct Backoff(TimeSpan Base, TimeSpan Max)
{
    /// <summary>500 ms growing to 30 s.</summary>
    public static Backoff Default { get; } = new(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(30));

    /// <summary>min(Max, Base&lt;&lt;attempt) scaled by (0.5 + 0.5*jitter), jitter in [0,1].</summary>
    public TimeSpan Delay(int attempt, double jitter)
    {
        if (attempt < 0) attempt = 0;
        long d = Max.Ticks;
        long b = Base.Ticks;
        if (b > 0 && attempt < 63)
        {
            long shifted = b << attempt;
            if (shifted > 0 && (shifted >> attempt) == b && shifted < d) d = shifted;
        }
        if (jitter < 0) jitter = 0;
        if (jitter > 1) jitter = 1;
        return TimeSpan.FromTicks((long)(d * (0.5 + 0.5 * jitter)));
    }
}

/// <summary>The seam between the forwarder and the gateway.</summary>
public interface IIngestSubmitter
{
    Task<SubmitReply> SubmitAsync(SubmitRequest request, CancellationToken ct);
}

/// <summary>Submits over a gRPC client, with a per-call deadline.</summary>
public sealed class GrpcIngestSubmitter : IIngestSubmitter
{
    private readonly Ingest.IngestClient client;
    private readonly TimeSpan? timeout;

    public GrpcIngestSubmitter(Ingest.IngestClient client, TimeSpan? timeout = null)
    {
        this.client = client;
        this.timeout = timeout;
    }

    public Task<SubmitReply> SubmitAsync(SubmitRequest request, CancellationToken ct)
    {
        DateTime? deadline = timeout is { } t ? DateTime.UtcNow + t : null;
        return client.SubmitAsync(request, deadline: deadline, cancellationToken: ct).ResponseAsync;
    }
}

/// <summary>Drains the spool to the gateway.</summary>
public sealed class Forwarder
{
    public required Spool Spool { get; init; }
    public required IIngestSubmitter Submitter { get; init; }
    public string AgentId { get; init; } = "";
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);
    public Backoff Backoff { get; init; } = Backoff.Default;
    public Func<double> Jitter { get; init; } = () => Random.Shared.NextDouble();
    public Func<TimeSpan, CancellationToken, Task> Sleep { get; init; } = (d, ct) => Task.Delay(d, ct);
    public TimeSpan Idle { get; init; } = TimeSpan.FromSeconds(1);
    public ILogger? Log { get; init; }

    private ILogger Logger => Log ?? NullLogger.Instance;

    /// <summary>
    /// Decides from the outcome of a submit. A message is deleted only on an
    /// explicit AA reply; nothing is deleted on an error or an unknown code.
    /// </summary>
    public static ForwardAction Classify(SubmitReply? reply, Exception? error)
    {
        if (error is not null) return ForwardAction.Keep;
        if (reply is null) return ForwardAction.Keep;
        return reply.Code switch
        {
            "AA" => ForwardAction.Delete,
            "AE" or "AR" => ForwardAction.Reject,
            _ => ForwardAction.Keep,
        };
    }

    /// <summary>
    /// Sends the pending messages oldest first and returns how many the gateway
    /// accepted. A rejected message is moved aside and the pass goes on; any
    /// other failure stops the pass with an exception and leaves the message
    /// pending. Message bodies are never logged.
    /// </summary>
    public async Task<int> Pass(CancellationToken ct)
    {
        var sent = 0;
        foreach (var name in Spool.Pending())
        {
            ct.ThrowIfCancellationRequested();
            var data = Spool.Read(name);
            SubmitReply? reply = null;
            Exception? subErr = null;
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(Timeout);
                try
                {
                    var request = new SubmitRequest { AgentId = AgentId, Source = name, Hl7 = Google.Protobuf.ByteString.CopyFrom(data) };
                    reply = await Submitter.SubmitAsync(request, cts.Token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    subErr = ex;
                }
            }
            switch (Classify(reply, subErr))
            {
                case ForwardAction.Delete:
                    Spool.Done(name);
                    sent++;
                    Logger.LogInformation("delivered {Name} code {Code} control id {ControlId}", name, reply!.Code, reply.ControlId);
                    break;
                case ForwardAction.Reject:
                    Spool.Reject(name, reply!.Ack);
                    Logger.LogWarning("rejected by gateway {Name} code {Code} control id {ControlId}", name, reply.Code, reply.ControlId);
                    break;
                default:
                    if (subErr is not null)
                    {
                        Logger.LogWarning(subErr, "submit failed, message {Name} kept", name);
                        ExceptionDispatchInfo.Capture(subErr).Throw();
                    }
                    Logger.LogWarning("unexpected reply, message {Name} kept, code {Code}", name, reply?.Code);
                    throw new InvalidOperationException($"unexpected reply code \"{reply?.Code}\" for {name}");
            }
        }
        return sent;
    }

    /// <summary>
    /// Passes until cancelled: backoff after an error, Idle after a clean pass.
    /// Completes normally on cancel.
    /// </summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                await Pass(ct).ConfigureAwait(false);
                attempt = 0;
                wait = Idle;
            }
            catch (Exception)
            {
                if (ct.IsCancellationRequested) return;
                wait = Backoff.Delay(attempt, Jitter());
                attempt++;
            }
            try
            {
                await Sleep(wait, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
