using System.Text.Json;
using LabGateway.Hl7;

namespace LabGateway.Tests;

/// <summary>
/// Runs the shared validator fixture table (the Rust crate in rust-hl7 reads
/// the same file) through <see cref="Hl7Message.Parse"/> and
/// <see cref="OruValidator.Validate"/>. Every record in it is synthetic.
/// </summary>
public class ValidatorFixtureTests
{
    private static readonly JsonElement[] Cases = LoadCases();

    private static JsonElement[] LoadCases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "validator-cases.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.EnumerateArray().Select(c => c.Clone()).ToArray();
    }

    public static IEnumerable<object[]> CaseNames() =>
        Cases.Select(c => new object[] { c.GetProperty("name").GetString()! });

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Case_gets_the_recorded_verdict(string name)
    {
        var c = Cases.Single(x => x.GetProperty("name").GetString() == name);
        var message = c.GetProperty("message").GetString()!;
        var parseError = c.GetProperty("parseError");

        if (parseError.ValueKind == JsonValueKind.String)
        {
            var ex = Assert.Throws<Hl7ParseException>(() => Hl7Message.Parse(message));
            Assert.Equal(parseError.GetString(), ex.Message);
            return;
        }

        var expected = c.GetProperty("issues").EnumerateArray()
            .Select(i => new ValidationIssue(
                i.GetProperty("location").GetString()!,
                i.GetProperty("message").GetString()!))
            .ToList();
        var actual = OruValidator.Validate(Hl7Message.Parse(message));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Table_has_unique_names() =>
        Assert.Equal(Cases.Length, Cases.Select(c => c.GetProperty("name").GetString()).Distinct().Count());

    [Fact]
    public void Sample_message_has_no_issues() =>
        Assert.Empty(OruValidator.Validate(Hl7Message.Parse(ParserTests.Sample())));
}
