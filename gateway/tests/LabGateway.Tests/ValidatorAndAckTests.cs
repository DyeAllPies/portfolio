using LabGateway.Hl7;

namespace LabGateway.Tests;

public class ValidatorAndAckTests
{
    private const string Head = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|C1|P|2.5.1\r";

    [Fact]
    public void Sample_message_is_valid() =>
        Assert.Empty(OruValidator.Validate(Hl7Message.Parse(ParserTests.Sample())));

    [Fact]
    public void Wrong_message_type_is_reported()
    {
        var msg = Hl7Message.Parse("MSH|^~\\&|A|B|C|D|20260101||ADT^A01|C1|P|2.5.1\rPID|1||X\rOBR|1");
        Assert.Contains(OruValidator.Validate(msg), i => i.Location == "MSH-9");
    }

    [Theory]
    [InlineData("PID|1||\rOBR|1", "PID-3")]
    [InlineData("PID|1||X", "OBR")]
    [InlineData("PID|1||X\rOBX|1|NM|718-7^Hgb^LN||1|g/dL|||||F\rOBR|1", "OBX[1]")]
    [InlineData("PID|1||X\rOBR|1\rOBX|1|NM|718-7^Hgb^LN||abc|g/dL|||||F", "OBX[1]-5")]
    [InlineData("PID|1||X\rOBR|1\rOBX|1|ZZ|718-7^Hgb^LN||1|g/dL|||||F", "OBX[1]-2")]
    [InlineData("PID|1||X\rOBR|1\rOBX|1|NM|^Hgb^LN||1|g/dL|||||F", "OBX[1]-3")]
    [InlineData("PID|1||X\rOBR|1\rOBX|1|NM|718-7^Hgb^LN||1|g/dL|||||Q", "OBX[1]-11")]
    public void Each_structural_error_names_its_location(string body, string location)
    {
        var issues = OruValidator.Validate(Hl7Message.Parse(Head + body));
        Assert.Contains(issues, i => i.Location == location);
    }

    [Fact]
    public void Ack_swaps_sender_and_echoes_control_id()
    {
        var msg = Hl7Message.Parse(ParserTests.Sample());
        var ack = Hl7Message.Parse(AckBuilder.Build(msg, "AA", now: new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        Assert.Equal("LABGATEWAY", ack.Msh.Get(3));
        Assert.Equal("SYNTHLAB", ack.Msh.Get(5));
        Assert.Equal("ACK", ack.Msh.Get(9, 1));
        Assert.Equal("AA", ack.First("MSA")!.Get(1));
        Assert.Equal("MSG00001", ack.First("MSA")!.Get(2));
        Assert.Null(ack.First("ERR"));
    }

    [Fact]
    public void Error_ack_carries_one_err_per_issue()
    {
        var ack = Hl7Message.Parse(AckBuilder.Build(null, "AE",
            [new ValidationIssue("PID-3", "missing"), new ValidationIssue("OBX[1]-5", "bad | value")]));
        var errs = ack.All("ERR").ToList();
        Assert.Equal(2, errs.Count);
        Assert.Equal("PID-3", errs[0].Get(2));
        Assert.Equal("bad   value", errs[1].Get(8));
    }
}
