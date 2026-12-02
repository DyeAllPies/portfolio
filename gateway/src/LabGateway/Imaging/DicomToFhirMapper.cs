using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Hl7.Fhir.Model;
using LabGateway.Fhir;
using FhirEndpoint = Hl7.Fhir.Model.Endpoint;

namespace LabGateway.Imaging;

/// <summary>Maps a DICOM study (QIDO-RS study and series level) to a FHIR R4 ImagingStudy. Pure: no I/O.</summary>
public sealed class DicomToFhirMapper(TimeSpan defaultOffset)
{
    public const string Dcm = "http://dicom.nema.org/resources/ontology/DCM";
    public const string EndpointId = "orthanc-dicomweb";

    public ImagingStudy Map(DicomStudy s, IReadOnlyList<DicomSeries> series, ImagingOptions o, ServiceRequest? order)
    {
        var ordered = series.OrderBy(x => x.Number ?? int.MaxValue).ToList();
        var study = new ImagingStudy
        {
            Id = IdFor(s.Uid),
            Status = ImagingStudy.ImagingStudyStatus.Available,
            Subject = new ResourceReference("Patient/" + OruToFhirMapper.PatientId(s.Issuer ?? o.PatientAuthority, s.PatientId)),
            Identifier = [new Identifier("urn:dicom:uid", "urn:oid:" + s.Uid) { Use = Identifier.IdentifierUse.Official }],
            Description = s.Description,
            Endpoint = [new ResourceReference($"Endpoint/{EndpointId}")],
        };
        if (s.Accession is not null)
            study.Identifier.Add(new Identifier("urn:hl7v2:obr-3", s.Accession)
            {
                Type = new CodeableConcept("http://terminology.hl7.org/CodeSystem/v2-0203", "ACSN"),
            });
        if (Started(s) is { } started) study.StartedElement = new FhirDateTime(started);

        var modalities = s.Modalities.Count > 0
            ? s.Modalities
            : ordered.Select(x => x.Modality).OfType<string>().ToList();
        study.Modality = modalities.Distinct().Select(m => new Coding(Dcm, m)).ToList();
        study.NumberOfSeries = s.NumberOfSeries ?? ordered.Count;
        study.NumberOfInstances = s.NumberOfInstances ??
            (ordered.All(x => x.NumberOfInstances.HasValue) ? ordered.Sum(x => x.NumberOfInstances!.Value) : null);

        study.Series = ordered.Select(x => new ImagingStudy.SeriesComponent
        {
            Uid = x.Uid,
            Number = x.Number,
            Modality = new Coding(Dcm, x.Modality ?? "OT"),
            Description = x.Description,
            NumberOfInstances = x.NumberOfInstances,
        }).ToList();

        if (order is not null)
            study.BasedOn = [new ResourceReference($"ServiceRequest/{order.Id}")];
        return study;
    }

    public static FhirEndpoint MapEndpoint(ImagingOptions o) => new()
    {
        Id = EndpointId,
        Status = FhirEndpoint.EndpointStatus.Active,
        ConnectionType = new Coding("http://terminology.hl7.org/CodeSystem/endpoint-connection-type", "dicom-wado-rs"),
        PayloadType = [new CodeableConcept("http://terminology.hl7.org/CodeSystem/endpoint-payload-type", "any")],
        PayloadMimeType = ["application/dicom"],
        Address = o.PublicDicomWebUrl,
    };

    private static string IdFor(string uid)
    {
        var id = "img-" + uid;
        if (id.Length <= 64) return id;
        return "img-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uid)))[..32].ToLowerInvariant();
    }

    private string? Started(DicomStudy s)
    {
        var d = s.Date;
        if (d is null || d.Length != 8 || !d.All(char.IsAsciiDigit)) return null;
        var date = $"{d[..4]}-{d[4..6]}-{d[6..8]}";
        var t = s.Time;
        if (string.IsNullOrEmpty(t)) return date;
        var digits = new string(t.TakeWhile(char.IsAsciiDigit).ToArray());
        if (digits.Length < 2) return date;
        digits = digits.PadRight(6, '0')[..6];
        var zone = defaultOffset == TimeSpan.Zero
            ? "Z"
            : (defaultOffset < TimeSpan.Zero ? "-" : "+") + defaultOffset.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        return $"{date}T{digits[..2]}:{digits[2..4]}:{digits[4..6]}{zone}";
    }
}
