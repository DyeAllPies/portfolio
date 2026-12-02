using System.Globalization;
using Hl7.Fhir.Model;
using HotChocolate;
using HotChocolate.Types;
using LabGateway.Storage;

namespace LabGateway.GraphQl;

public sealed class Query
{
    private const string PatientPrefix = "Patient/";

    [UsePaging(IncludeTotalCount = true, DefaultPageSize = 20, MaxPageSize = 100)]
    public IEnumerable<PatientDto> GetPatients(IResultStore store, string? family = null)
    {
        var patients = store.List("Patient").OfType<Patient>().Select(ToDto);
        if (!string.IsNullOrEmpty(family))
            patients = patients.Where(p => p.Family is not null
                && p.Family.Contains(family, StringComparison.OrdinalIgnoreCase));
        return patients.ToList();
    }

    public PatientDto? GetPatient(IResultStore store, [ID] string id) =>
        store.Get("Patient", TrimPrefix(id)) is Patient p ? ToDto(p) : null;

    [UsePaging(IncludeTotalCount = true, DefaultPageSize = 20, MaxPageSize = 100)]
    public IEnumerable<ObservationDto> GetObservations(
        IResultStore store, [ID] string patientId, bool abnormalOnly = false, string? code = null)
    {
        var observations = store.List("Observation", PatientPrefix + TrimPrefix(patientId))
            .OfType<Observation>().Select(ToDto);
        if (abnormalOnly)
            observations = observations.Where(o => o.Abnormal);
        if (!string.IsNullOrEmpty(code))
            observations = observations.Where(o => o.Code == code);
        return observations.ToList();
    }

    private static string TrimPrefix(string id) =>
        id.StartsWith(PatientPrefix, StringComparison.Ordinal) ? id[PatientPrefix.Length..] : id;

    private static PatientDto ToDto(Patient p) => new(
        p.Id,
        p.Identifier.FirstOrDefault()?.Value,
        p.Name.FirstOrDefault()?.Family,
        p.Name.FirstOrDefault()?.Given.FirstOrDefault(),
        p.BirthDate,
        p.Gender?.ToString().ToLowerInvariant());

    private static ObservationDto ToDto(Observation o)
    {
        var coding = o.Code?.Coding.FirstOrDefault();
        string? value = null, unit = null;
        switch (o.Value)
        {
            case Quantity q:
                value = q.Value?.ToString(CultureInfo.InvariantCulture);
                unit = q.Unit;
                break;
            case FhirString s:
                value = s.Value;
                break;
            case CodeableConcept cc:
                value = cc.Coding.FirstOrDefault()?.Display ?? cc.Text ?? cc.Coding.FirstOrDefault()?.Code;
                break;
        }
        var flag = o.Interpretation.FirstOrDefault()?.Coding.FirstOrDefault()?.Code;
        return new ObservationDto(
            o.Id,
            TrimPrefix(o.Subject?.Reference ?? ""),
            coding?.Code,
            coding?.Display,
            value,
            unit,
            o.ReferenceRange.FirstOrDefault()?.Text,
            (o.Status?.ToString() ?? "unknown").ToLowerInvariant(),
            (o.Effective as FhirDateTime)?.Value,
            flag,
            !string.IsNullOrEmpty(flag) && flag != "N");
    }
}
