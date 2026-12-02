using System.Text.Json;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using LabGateway.Fhir;
using LabGateway.Imaging;

namespace LabGateway.Tests;

public class ImagingMapperTests
{
    public static readonly ImagingOptions Options = new("http://localhost:8042/dicom-web", "SYNTHMRN");

    public static DicomStudy Study(string uid = "2.25.1", string? issuer = "SYNTHMRN", string? date = "20261130",
        string? time = "090000", string? accession = "ACC7001", IReadOnlyList<string>? modalities = null,
        int? nSeries = 2, int? nInstances = 2) =>
        new(uid, "SYN000123", issuer, accession, date, time, "XR Chest 2 Views", modalities ?? ["CR"], nSeries, nInstances);

    public static readonly IReadOnlyList<DicomSeries> TwoSeries =
    [
        new("2.25.1.2", "CR", 2, "LAT", 1),
        new("2.25.1.1", "CR", 1, "PA", 1),
    ];

    private static ImagingStudy Map(DicomStudy s, IReadOnlyList<DicomSeries>? series = null, ImagingOptions? o = null,
        ServiceRequest? order = null, TimeSpan? offset = null) =>
        new DicomToFhirMapper(offset ?? TimeSpan.Zero).Map(s, series ?? TwoSeries, o ?? Options, order);

    [Fact]
    public void Study_maps_ids_identifiers_status_subject()
    {
        var s = Map(Study());
        Assert.Equal("img-2.25.1", s.Id);
        Assert.Contains(s.Identifier, i => i.System == "urn:dicom:uid" && i.Value == "urn:oid:2.25.1" &&
                                           i.Use == Identifier.IdentifierUse.Official);
        Assert.Contains(s.Identifier, i => i.System == "urn:hl7v2:obr-3" && i.Value == "ACC7001" &&
                                           i.Type.Coding[0].Code == "ACSN");
        Assert.Equal(ImagingStudy.ImagingStudyStatus.Available, s.Status);
        Assert.Equal("Patient/pat-SYNTHMRN-SYN000123", s.Subject.Reference);
        Assert.Equal("Endpoint/orthanc-dicomweb", s.Endpoint[0].Reference);
    }

    [Fact]
    public void Missing_issuer_uses_the_configured_authority()
    {
        var s = Map(Study(issuer: null), o: new ImagingOptions("http://x", "X"));
        Assert.Equal("Patient/pat-X-SYN000123", s.Subject.Reference);
    }

    [Fact]
    public void Started_uses_date_time_and_offset()
    {
        Assert.Equal("2026-11-30T09:00:00Z", Map(Study()).StartedElement.Value);
        Assert.Equal("2026-11-30T09:00:00-03:00", Map(Study(), offset: TimeSpan.FromHours(-3)).StartedElement.Value);
        Assert.Equal("2026-11-30", Map(Study(time: null)).StartedElement.Value);
        Assert.Null(Map(Study(date: null)).StartedElement);
    }

    [Fact]
    public void Series_carry_uid_number_modality_description_counts()
    {
        var s = Map(Study());
        Assert.Equal(2, s.Series.Count);
        Assert.Equal("2.25.1.1", s.Series[0].Uid);
        Assert.Equal(1, s.Series[0].Number);
        Assert.Equal("CR", s.Series[0].Modality.Code);
        Assert.Equal("PA", s.Series[0].Description);
        Assert.Equal(1, s.Series[0].NumberOfInstances);
        Assert.Equal("2.25.1.2", s.Series[1].Uid);
        Assert.Equal(2, s.Series[1].Number);
    }

    [Fact]
    public void Counts_and_modalities_fall_back_to_the_series()
    {
        var s = Map(Study(modalities: [], nSeries: null, nInstances: null));
        Assert.Equal(2, s.NumberOfSeries);
        Assert.Equal(2, s.NumberOfInstances);
        Assert.Equal("CR", Assert.Single(s.Modality).Code);
    }

    [Fact]
    public void Order_adds_basedOn_only_when_found()
    {
        var with = Map(Study(), order: new ServiceRequest { Id = "sr-ACC7001" });
        Assert.Equal("ServiceRequest/sr-ACC7001", Assert.Single(with.BasedOn).Reference);
        Assert.Empty(Map(Study()).BasedOn);
    }

    [Fact]
    public void Long_uid_gets_a_hashed_id_of_at_most_64_chars()
    {
        var a = Map(Study(uid: "2.25." + new string('1', 59))).Id;
        var b = Map(Study(uid: "2.25." + new string('2', 59))).Id;
        Assert.Equal(36, a.Length);
        Assert.Matches("^img-[0-9a-f]{32}$", a);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Study_without_patient_id_is_skipped_by_the_parser()
    {
        var json = """
            [{"0020000D":{"vr":"UI","Value":["2.25.1"]}},
             {"0020000D":{"vr":"UI","Value":["2.25.2"]},"00100020":{"vr":"LO","Value":["P1"]}}]
            """;
        Assert.Equal("2.25.2", Assert.Single(DicomJson.ParseStudies(json)).Uid);
    }

    [Fact]
    public void Imaging_study_round_trips_through_fhir_json()
    {
        var options = new JsonSerializerOptions().ForFhir(ModelInfo.ModelInspector);
        var json = JsonSerializer.Serialize(Map(Study()), options);
        var back = JsonSerializer.Deserialize<ImagingStudy>(json, options)!;
        Assert.Equal("img-2.25.1", back.Id);
        Assert.Equal(2, back.Series.Count);
    }

    [Fact]
    public void Dicom_json_reads_strings_numbers_and_missing_values()
    {
        var json = """
            [{"0020000D":{"vr":"UI","Value":["2.25.1"]},
              "00100020":{"vr":"LO","Value":["P1","P2"]},
              "00201206":{"vr":"IS","Value":[3]},
              "00201208":{"vr":"IS"},
              "00081030":{"vr":"LO","Value":[]},
              "00080061":{"vr":"CS","Value":["CT","MR"]}}]
            """;
        var s = Assert.Single(DicomJson.ParseStudies(json));
        Assert.Equal("P1", s.PatientId);
        Assert.Equal(3, s.NumberOfSeries);
        Assert.Null(s.NumberOfInstances);
        Assert.Null(s.Description);
        Assert.Equal(["CT", "MR"], s.Modalities);
        Assert.Empty(DicomJson.ParseStudies(""));
        Assert.Empty(DicomJson.ParseStudies("[]"));
    }

    [Fact]
    public void Endpoint_points_at_the_public_dicomweb_url()
    {
        var e = DicomToFhirMapper.MapEndpoint(Options);
        Assert.Equal("orthanc-dicomweb", e.Id);
        Assert.Equal("http://localhost:8042/dicom-web", e.Address);
        Assert.Equal("dicom-wado-rs", e.ConnectionType.Code);
    }
}
