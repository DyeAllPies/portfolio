using System.Globalization;
using Hl7.Fhir.Model;
using LabGateway.Hl7;

namespace LabGateway.Fhir;

/// <summary>
/// Maps a validated HL7 v2 ORM^O01 imaging order to a FHIR R4 collection
/// Bundle: the Patient and one ServiceRequest per OBR. The ServiceRequest id
/// comes from the accession (OBR-3), so the same order maps to the same id and
/// an ImagingStudy with that accession can point at it.
/// </summary>
public sealed class OrmToFhirMapper(TimeSpan defaultOffset)
{
    private readonly OruToFhirMapper _ts = new(defaultOffset);

    public static string OrderId(string accession) => "sr-" + OruToFhirMapper.SafeId(accession);

    public Bundle Map(Hl7Message msg)
    {
        var pid = msg.First("PID") ?? throw new InvalidOperationException("PID missing; validate first.");
        var orc = msg.First("ORC");
        var patient = OruToFhirMapper.MapPatient(pid);
        var bundle = new Bundle
        {
            Type = Bundle.BundleType.Collection,
            Identifier = new Identifier("urn:hl7v2:msh-10", msg.Msh.Get(10)),
            Timestamp = _ts.ParseTs(msg.Msh.Get(7)) is { } ts ? DateTimeOffset.Parse(ts, CultureInfo.InvariantCulture) : null,
        };
        Add(bundle, patient);

        foreach (var obr in msg.All("OBR"))
        {
            var order = new ServiceRequest
            {
                Id = OrderId(obr.Get(3)),
                Identifier = [new Identifier("urn:hl7v2:obr-3", obr.Get(3))],
                Status = orc?.Get(1) switch
                {
                    "NW" or "XO" => RequestStatus.Active,
                    "CA" or "DC" or "OC" => RequestStatus.Revoked,
                    _ => RequestStatus.Unknown,
                },
                Intent = RequestIntent.Order,
                Category = [new CodeableConcept("http://snomed.info/sct", "363679005", "Imaging", "Imaging")],
                Code = OruToFhirMapper.Coded(obr, 4, OruToFhirMapper.Loinc),
                Subject = new ResourceReference($"Patient/{patient.Id}"),
            };
            if (orc is not null && orc.Get(2).Length > 0)
                order.Identifier.Add(new Identifier("urn:hl7v2:orc-2", orc.Get(2)));
            var authored = new[] { orc?.Get(9) ?? "", obr.Get(6), msg.Msh.Get(7) }
                .Select(_ts.ParseTs).FirstOrDefault(t => t is not null);
            if (authored is not null) order.AuthoredOnElement = new FhirDateTime(authored);
            Add(bundle, order);
        }
        return bundle;
    }

    private static void Add(Bundle bundle, Resource resource) =>
        bundle.Entry.Add(new Bundle.EntryComponent
        {
            FullUrl = $"{OruToFhirMapper.BaseUrl}{resource.TypeName}/{resource.Id}",
            Resource = resource,
        });
}
