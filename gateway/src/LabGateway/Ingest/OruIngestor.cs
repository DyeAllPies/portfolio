using Hl7.Fhir.Model;
using LabGateway.Fhir;
using LabGateway.Hl7;
using LabGateway.Storage;

namespace LabGateway.Ingest;

public sealed record IngestOutcome(
    Hl7Message? Message, string Code, IReadOnlyList<ValidationIssue> Issues, Bundle? Bundle);

/// <summary>Parse, validate, map and store one ORU^R01. Shared by the REST and gRPC entry points.</summary>
public sealed class OruIngestor(OruToFhirMapper mapper, IResultStore store)
{
    public IngestOutcome Process(string text)
    {
        Hl7Message msg;
        try { msg = Hl7Message.Parse(text); }
        catch (Hl7ParseException ex)
        {
            return new IngestOutcome(null, "AR", [new ValidationIssue("message", ex.Message)], null);
        }

        var issues = OruValidator.Validate(msg);
        if (issues.Count > 0)
            return new IngestOutcome(msg, "AE", issues, null);

        var bundle = mapper.Map(msg);
        store.Save(bundle);
        return new IngestOutcome(msg, "AA", [], bundle);
    }
}
