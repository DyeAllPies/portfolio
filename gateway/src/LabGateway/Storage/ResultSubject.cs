using Hl7.Fhir.Model;

namespace LabGateway.Storage;

/// <summary>The reference a search by patient or subject matches a resource on.</summary>
internal static class ResultSubject
{
    public static string? Of(Resource r) => r switch
    {
        Observation o => o.Subject?.Reference,
        Specimen s => s.Subject?.Reference,
        ImagingStudy i => i.Subject?.Reference,
        ServiceRequest sr => sr.Subject?.Reference,
        Patient p => $"Patient/{p.Id}",
        _ => null,
    };
}
