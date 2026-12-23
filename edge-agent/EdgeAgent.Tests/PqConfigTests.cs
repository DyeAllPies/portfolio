namespace EdgeAgent.Tests;

public sealed class PqConfigTests
{
    [Theory]
    [InlineData("required", PqMode.Required)]
    [InlineData("preferred", PqMode.Preferred)]
    [InlineData("off", PqMode.Off)]
    public void ParseAcceptsTheThreeModes(string s, PqMode want) => Assert.Equal(want, PqConfig.Parse(s));

    [Theory]
    [InlineData("")]
    [InlineData("Required")]
    [InlineData(" off")]
    [InlineData("off ")]
    [InlineData("on")]
    public void ParseRejectsAnythingElse(string s)
    {
        var ex = Assert.Throws<FormatException>(() => PqConfig.Parse(s));
        Assert.Equal($"invalid post-quantum mode \"{s}\": want required, preferred or off", ex.Message);
    }

    [Fact]
    public void NameOfAnUnknownModeThrows() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PqConfig.Name((PqMode)42));

    [Theory]
    [InlineData(PqMode.Required, "X25519MLKEM768", "TLSv1.3")]
    [InlineData(PqMode.Preferred, "X25519MLKEM768:X25519", "TLSv1.3")]
    [InlineData(PqMode.Off, "X25519:secp256r1:secp384r1", "TLSv1.2")]
    public void EachShippedConfPinsItsGroups(PqMode mode, string groups, string minProtocol)
    {
        var lines = File.ReadAllLines(PqConfig.ConfPath(mode)).Select(l => l.Trim()).ToList();
        Assert.Single(lines, l => l.StartsWith("Groups", StringComparison.Ordinal));
        Assert.Single(lines, l => l.StartsWith("MinProtocol", StringComparison.Ordinal));
        Assert.Contains($"Groups = {groups}", lines);
        Assert.Contains($"MinProtocol = {minProtocol}", lines);
        Assert.Equal(groups, PqConfig.Groups(mode));
    }

    [Fact]
    public void OffOffersNoHybridGroup() => Assert.DoesNotContain("MLKEM", PqConfig.Groups(PqMode.Off));

    [Fact]
    public void ApplyWhereOpenSslIsNotTheTlsStackRefusesRequiredAndOff()
    {
        if (OperatingSystem.IsLinux()) return; // Apply would pin this test process
        var ex = Assert.Throws<PlatformNotSupportedException>(() => PqConfig.Apply(PqMode.Required));
        Assert.Equal("-pq required needs OpenSSL", ex.Message);
        Assert.Throws<PlatformNotSupportedException>(() => PqConfig.Apply(PqMode.Off));
        PqConfig.Apply(PqMode.Preferred);
    }
}
