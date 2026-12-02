using System.Text.Json;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using LabGateway.Fhir;
using LabGateway.Hl7;

namespace LabGateway.Tests;

public class MapperTests
{
    private static Bundle MapSample() =>
        new OruToFhirMapper().Map(Hl7Message.Parse(ParserTests.Sample()));

    private static List<T> Of<T>(Bundle b) where T : Resource =>
        b.Entry.Select(e => e.Resource).OfType<T>().ToList();

    private static Observation ByLoinc(Bundle b, string code) =>
        Of<Observation>(b).Single(o => o.Code.Coding[0].Code == code);

    [Fact]
    public void Bundle_holds_one_patient_two_specimens_and_one_observation_per_obx()
    {
        var b = MapSample();
        Assert.Equal(Bundle.BundleType.Collection, b.Type);
        Assert.Single(Of<Patient>(b));
        Assert.Equal(2, Of<Specimen>(b).Count);
        Assert.Equal(4, Of<Observation>(b).Count);
        Assert.Equal("MSG00001", b.Identifier.Value);
    }

    [Fact]
    public void Patient_is_mapped_from_pid()
    {
        var p = Of<Patient>(MapSample()).Single();
        Assert.Equal("pat-SYNTHMRN-SYN000123", p.Id);
        Assert.Equal("urn:id:SYNTHMRN", p.Identifier[0].System);
        Assert.Equal("SYN000123", p.Identifier[0].Value);
        Assert.Equal("TESTPATIENT", p.Name[0].Family);
        Assert.Equal("ALPHA", p.Name[0].Given.Single());
        Assert.Equal("1985-04-12", p.BirthDate);
        Assert.Equal(AdministrativeGender.Female, p.Gender);
    }

    [Fact]
    public void Numeric_result_becomes_a_ucum_quantity_with_loinc_code()
    {
        var hgb = ByLoinc(MapSample(), "718-7");
        Assert.Equal(OruToFhirMapper.Loinc, hgb.Code.Coding[0].System);
        Assert.Equal("Hemoglobin [Mass/volume] in Blood", hgb.Code.Coding[0].Display);
        var q = Assert.IsType<Quantity>(hgb.Value);
        Assert.Equal(10.9m, q.Value);
        Assert.Equal(OruToFhirMapper.Ucum, q.System);
        Assert.Equal("g/dL", q.Code);
        Assert.Equal(ObservationStatus.Final, hgb.Status);
        Assert.Equal("laboratory", hgb.Category[0].Coding[0].Code);
    }

    [Fact]
    public void Reference_range_and_interpretation_are_mapped()
    {
        var b = MapSample();
        var hgb = ByLoinc(b, "718-7");
        Assert.Equal(12.0m, hgb.ReferenceRange[0].Low.Value);
        Assert.Equal(15.5m, hgb.ReferenceRange[0].High.Value);
        Assert.Equal("L", hgb.Interpretation[0].Coding[0].Code);
        Assert.Equal(OruToFhirMapper.Interpretation, hgb.Interpretation[0].Coding[0].System);
        Assert.Equal("H", ByLoinc(b, "777-3").Interpretation[0].Coding[0].Code);
    }

    [Fact]
    public void Observations_point_at_their_patient_and_their_orders_specimen()
    {
        var b = MapSample();
        var specimens = Of<Specimen>(b);
        Assert.Equal($"Specimen/{specimens[0].Id}", ByLoinc(b, "718-7").Specimen.Reference);
        Assert.Equal($"Specimen/{specimens[1].Id}", ByLoinc(b, "2345-7").Specimen.Reference);
        Assert.All(Of<Observation>(b), o => Assert.Equal("Patient/pat-SYNTHMRN-SYN000123", o.Subject.Reference));
    }

    [Fact]
    public void Spm_overrides_specimen_type_and_accession()
    {
        var first = Of<Specimen>(MapSample())[0];
        Assert.Equal("BLD", first.Type.Coding[0].Code);
        Assert.Equal("SPEC9001", first.AccessionIdentifier.Value);
        Assert.Equal("2026-11-30T09:15:00-03:00", ((FhirDateTime)first.Collection.Collected).Value);
    }

    [Fact]
    public void Effective_time_keeps_the_message_offset()
    {
        var hgb = ByLoinc(MapSample(), "718-7");
        Assert.Equal("2026-11-30T12:00:00-03:00", ((FhirDateTime)hgb.Effective).Value);
    }

    [Theory]
    [InlineData("2026", "2026")]
    [InlineData("202611", "2026-11")]
    [InlineData("20261130", "2026-11-30")]
    [InlineData("202611301430", "2026-11-30T14:30:00Z")]
    [InlineData("20261130143005+0100", "2026-11-30T14:30:05+01:00")]
    [InlineData("20261130143005.123-0300", "2026-11-30T14:30:05-03:00")]
    [InlineData("garbage", null)]
    public void Hl7_timestamps_become_fhir_datetimes(string ts, string? expected) =>
        Assert.Equal(expected, new OruToFhirMapper().ParseTs(ts));

    [Fact]
    public void Naive_timestamps_take_the_configured_offset() =>
        Assert.Equal("2026-11-30T14:30:00-03:00",
            new OruToFhirMapper(TimeSpan.FromHours(-3)).ParseTs("202611301430"));

    [Fact]
    public void Mapping_is_deterministic()
    {
        var ids1 = MapSample().Entry.Select(e => e.FullUrl).ToList();
        var ids2 = MapSample().Entry.Select(e => e.FullUrl).ToList();
        Assert.Equal(ids1, ids2);
        Assert.Equal(ids1.Count, ids1.Distinct().Count());
    }

    [Fact]
    public void String_and_coded_values_and_open_ranges_are_mapped()
    {
        var msg = Hl7Message.Parse(
            "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|C1|P|2.5.1\rPID|1||X\rOBR|1\r" +
            "OBX|1|ST|5778-6^Color of Urine^LN||Yellow||||||F\r" +
            "OBX|2|CWE|5767-9^Appearance of Urine^LN||LA25264-5^Clear^LN||||||F\r" +
            "OBX|3|NM|2160-0^Creatinine^LN||0.9|mg/dL|<1.3|||F\r");
        var b = new OruToFhirMapper().Map(msg);
        Assert.Equal("Yellow", ((FhirString)ByLoinc(b, "5778-6").Value).Value);
        Assert.Equal("LA25264-5", ((CodeableConcept)ByLoinc(b, "5767-9").Value).Coding[0].Code);
        var range = ByLoinc(b, "2160-0").ReferenceRange[0];
        Assert.Null(range.Low);
        Assert.Equal(1.3m, range.High.Value);
    }

    [Fact]
    public void Bundle_round_trips_through_fhir_json()
    {
        var options = new JsonSerializerOptions().ForFhir(ModelInfo.ModelInspector);
        var json = JsonSerializer.Serialize(MapSample(), options);
        var back = JsonSerializer.Deserialize<Bundle>(json, options)!;
        Assert.Equal(7, back.Entry.Count);
        Assert.Contains("\"resourceType\":\"Bundle\"", json);
    }
}
