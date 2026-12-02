using Hl7.Fhir.Model;
using LabGateway.Fhir;
using LabGateway.Storage;

namespace LabGateway.Imaging;

public sealed record ImagingOptions(string PublicDicomWebUrl, string PatientAuthority);

/// <summary>Pulls the studies from the PACS, maps them and stores the result. Re-running yields the same ids.</summary>
public sealed class ImagingSync(IDicomWebClient? pacs, IResultStore store, DicomToFhirMapper mapper, ImagingOptions options)
{
    /// <summary>False, and nothing done, when no PACS is configured. PACS errors propagate.</summary>
    public async System.Threading.Tasks.Task<bool> SyncAsync(CancellationToken ct)
    {
        if (pacs is null) return false;

        var bundle = new Bundle { Type = Bundle.BundleType.Collection };
        bundle.Entry.Add(Entry(DicomToFhirMapper.MapEndpoint(options)));
        foreach (var study in await pacs.StudiesAsync(ct))
        {
            var series = await pacs.SeriesAsync(study.Uid, ct);
            var order = study.Accession is { } acc ? store.Get("ServiceRequest", OrmToFhirMapper.OrderId(acc)) as ServiceRequest : null;
            bundle.Entry.Add(Entry(mapper.Map(study, series, options, order)));
        }
        store.Save(bundle);
        return true;
    }

    private static Bundle.EntryComponent Entry(Resource r) => new()
    {
        FullUrl = $"{OruToFhirMapper.BaseUrl}{r.TypeName}/{r.Id}",
        Resource = r,
    };
}
