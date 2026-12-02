using LabGateway.Hl7;

namespace LabGateway.Tests;

public class ParserTests
{
    internal static string Sample(string name = "oru_r01_cbc_glucose.hl7") =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", name));

    [Fact]
    public void Msh_fields_follow_standard_numbering()
    {
        var msg = Hl7Message.Parse(Sample());
        Assert.Equal("|", msg.Msh.Get(1));
        Assert.Equal("^~\\&", msg.Msh.Get(2));
        Assert.Equal("SYNTHLAB", msg.Msh.Get(3));
        Assert.Equal("ORU", msg.Msh.Get(9, 1));
        Assert.Equal("R01", msg.Msh.Get(9, 2));
        Assert.Equal("MSG00001", msg.Msh.Get(10));
        Assert.Equal("2.5.1", msg.Msh.Get(12));
    }

    [Fact]
    public void Segments_and_components_are_split()
    {
        var msg = Hl7Message.Parse(Sample());
        Assert.Equal(10, msg.Segments.Count);
        Assert.Equal(2, msg.All("OBR").Count());
        Assert.Equal(4, msg.All("OBX").Count());
        var pid = msg.First("PID")!;
        Assert.Equal("SYN000123", pid.Get(3, 1));
        Assert.Equal("SYNTHMRN", pid.Get(3, 4));
        Assert.Equal("TESTPATIENT", pid.Get(5, 1));
        Assert.Equal("ALPHA", pid.Get(5, 2));
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Any_line_terminator_is_accepted(string eol)
    {
        var text = Sample().Replace("\r", eol);
        Assert.Equal(10, Hl7Message.Parse(text).Segments.Count);
    }

    [Fact]
    public void Escape_sequences_are_resolved()
    {
        var msg = Hl7Message.Parse("MSH|^~\\&|A|B|C|D|20260101||ORU^R01|1|P|2.5.1\rNTE|1||a \\F\\ b \\S\\ c \\E\\ d \\X41\\");
        Assert.Equal("a | b ^ c \\ d \\X41\\", msg.First("NTE")!.Get(3));
    }

    [Fact]
    public void Custom_encoding_characters_are_read_from_msh()
    {
        var msg = Hl7Message.Parse("MSH#*~\\&#A#B#C#D#20260101##ORU*R01#1#P#2.5.1\rPID#1##X1*Y*Z*AUTH");
        Assert.Equal("R01", msg.Msh.Get(9, 2));
        Assert.Equal("AUTH", msg.First("PID")!.Get(3, 4));
    }

    [Fact]
    public void Repetitions_are_counted_and_addressable()
    {
        var msg = Hl7Message.Parse("MSH|^~\\&|A|B|C|D|20260101||ORU^R01|1|P|2.5.1\rPID|1||ID1^^^A~ID2^^^B");
        var pid = msg.First("PID")!;
        Assert.Equal(2, pid.Repetitions(3));
        Assert.Equal("ID2", pid.Get(3, 1, repetition: 2));
        Assert.Equal("", pid.Get(3, 1, repetition: 3));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("PID|1||X")]
    [InlineData("MSH|")]
    public void Malformed_input_throws(string text) =>
        Assert.Throws<Hl7ParseException>(() => Hl7Message.Parse(text));

    [Fact]
    public void Missing_fields_read_as_empty()
    {
        var pid = Hl7Message.Parse(Sample()).First("PID")!;
        Assert.Equal("", pid.Get(99));
        Assert.Equal("", pid.Get(5, 9));
    }
}
