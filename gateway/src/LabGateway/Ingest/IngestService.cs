using System.Text;
using Grpc.Core;
using LabGateway.Hl7;

namespace LabGateway.Ingest;

/// <summary>
/// gRPC entry for edge agents. A refused message is a reply with code AE or AR,
/// never an RpcException, so the agent can tell "refused" from "unreachable".
/// </summary>
public sealed class IngestService(OruIngestor ingestor, ILogger<IngestService> log) : Ingest.IngestBase
{
    public override Task<SubmitReply> Submit(SubmitRequest request, ServerCallContext context)
    {
        var outcome = ingestor.Process(Encoding.UTF8.GetString(request.Hl7.Span));
        // Never log the message body: it is patient data.
        log.LogInformation("ingest agent_id={AgentId} source={Source} code={Code}",
            request.AgentId, request.Source, outcome.Code);
        return Task.FromResult(new SubmitReply
        {
            Code = outcome.Code,
            ControlId = outcome.Message?.Msh.Get(10) ?? "",
            Ack = AckBuilder.Build(outcome.Message, outcome.Code, outcome.Issues),
        });
    }
}
