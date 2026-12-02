using Hl7.Fhir.Model;
using LabGateway.Fhir;
using LabGateway.Hl7;

namespace LabGateway.Tests;

public class OrmTests
{
    public static string Sample() => ParserTests.Sample("orm_o01_chest_xray.hl7");

    private static Hl7Message Msg(string control = "NW") =>
        Hl7Message.Parse(Sample().Replace("ORC|NW|", $"ORC|{control}|"));

    [Fact]
    public void Sample_splits_into_the_documented_fields()
    {
        var segs = Sample().Split('\r');
        Assert.Equal("20261130083000+0000", segs.Single(s => s.StartsWith("ORC|")).Split('|')[9]);
        var obr = segs.Single(s => s.StartsWith("OBR|")).Split('|');
        Assert.Equal("20261130083000+0000", obr[6]);
        Assert.Equal("CR", obr[24]);
        Assert.Contains("Synthetic", segs[^1]);
        Assert.Empty(OrmValidator.Validate(Hl7Message.Parse(Sample())));
    }

    [Theory]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ADT^A01|C1|P|2.5.1\rPID|1||X\rORC|NW\rOBR|1||ACC1|X^Y", "MSH-9")]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ORM^O01|C1|P|2.5.1\rORC|NW\rOBR|1||ACC1|X^Y", "PID")]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ORM^O01|C1|P|2.5.1\rPID|1||\rORC|NW\rOBR|1||ACC1|X^Y", "PID-3")]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ORM^O01|C1|P|2.5.1\rPID|1||X\rOBR|1||ACC1|X^Y", "ORC")]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ORM^O01|C1|P|2.5.1\rPID|1||X\rORC|\rOBR|1||ACC1|X^Y", "ORC-1")]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ORM^O01|C1|P|2.5.1\rPID|1||X\rORC|NW", "OBR")]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ORM^O01|C1|P|2.5.1\rPID|1||X\rORC|NW\rOBR|1|||X^Y", "OBR-3")]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ORM^O01|C1|P|2.5.1\rPID|1||X\rORC|NW\rOBR|1||ACC1|", "OBR-4")]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ORM^O01||P|2.5.1\rPID|1||X\rORC|NW\rOBR|1||ACC1|X^Y", "MSH-10")]
    [InlineData("MSH|^~\\&|A|B|C|D|20260101||ORM^O01|C1|P|3.0\rPID|1||X\rORC|NW\rOBR|1||ACC1|X^Y", "MSH-12")]
    public void Orm_validator_one_issue_per_rule(string text, string location)
    {
        var issue = Assert.Single(OrmValidator.Validate(Hl7Message.Parse(text)));
        Assert.Equal(location, issue.Location);
    }

    [Fact]
    public void Orm_maps_to_service_request()
    {
        var bundle = new OrmToFhirMapper(TimeSpan.Zero).Map(Msg());
        Assert.Equal("ORM00001", bundle.Identifier.Value);
        var sr = bundle.Entry.Select(e => e.Resource).OfType<ServiceRequest>().Single();
        Assert.Equal("sr-ACC7001", sr.Id);
        Assert.Equal(RequestStatus.Active, sr.Status);
        Assert.Equal(RequestIntent.Order, sr.Intent);
        Assert.Equal("36643-5", sr.Code.Coding[0].Code);
        Assert.Equal("http://loinc.org", sr.Code.Coding[0].System);
        Assert.Equal("Patient/pat-SYNTHMRN-SYN000123", sr.Subject.Reference);
        Assert.Equal("2026-11-30T08:30:00+00:00", sr.AuthoredOnElement.Value);
        Assert.Contains(sr.Identifier, i => i.System == "urn:hl7v2:obr-3" && i.Value == "ACC7001");
        Assert.Contains(sr.Identifier, i => i.System == "urn:hl7v2:orc-2" && i.Value == "PLC7001");
        Assert.Equal("363679005", sr.Category[0].Coding[0].Code);
        Assert.Single(bundle.Entry.Select(e => e.Resource).OfType<Patient>());
    }

    [Theory]
    [InlineData("NW", RequestStatus.Active)]
    [InlineData("CA", RequestStatus.Revoked)]
    [InlineData("XX", RequestStatus.Unknown)]
    public void Orm_order_control_sets_status(string control, RequestStatus expected)
    {
        var sr = new OrmToFhirMapper(TimeSpan.Zero).Map(Msg(control)).Entry
            .Select(e => e.Resource).OfType<ServiceRequest>().Single();
        Assert.Equal(expected, sr.Status);
    }

    [Fact]
    public void Ack_for_orm_reads_ack_o01()
    {
        var ack = AckBuilder.Build(Hl7Message.Parse(Sample()), "AA");
        Assert.Contains("|ACK^O01^ACK|", ack);
        Assert.Contains("MSA|AA|ORM00001", ack);
        Assert.Contains("|ACK^R01^ACK|", AckBuilder.Build(null, "AR"));
    }
}
