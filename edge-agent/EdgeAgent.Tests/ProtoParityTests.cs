namespace EdgeAgent.Tests;

/// <summary>Skips where the gateway's copy of the contract is not present (the agent's image build has no gateway directory).</summary>
public sealed class GatewayProtoFactAttribute : FactAttribute
{
    public GatewayProtoFactAttribute()
    {
        var theirs = ProtoPaths.Gateway();
        if (theirs is null || !File.Exists(theirs)) Skip = "gateway proto not present";
    }
}

internal static class ProtoPaths
{
    private static string? AgentRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "EdgeAgent", "Protos", "ingest.proto"))) return d.FullName;
        }
        return null;
    }

    public static string Mine() => Path.Combine(AgentRoot() ?? throw new FileNotFoundException("EdgeAgent/Protos/ingest.proto not found above the test output"),
        "EdgeAgent", "Protos", "ingest.proto");

    public static string? Gateway()
    {
        var root = AgentRoot();
        return root is null ? null : Path.GetFullPath(Path.Combine(root, "..", "gateway", "src", "LabGateway", "Protos", "ingest.proto"));
    }
}

public sealed class ProtoParityTests
{
    private static string Norm(string s) => s.Replace("\r\n", "\n");

    /// <summary>Keeps the agent's copy of the contract identical to the gateway's.</summary>
    [GatewayProtoFact]
    public void ProtoMatchesGateway()
    {
        var mine = File.ReadAllText(ProtoPaths.Mine());
        var theirs = File.ReadAllText(ProtoPaths.Gateway()!);
        Assert.True(Norm(mine) == Norm(theirs), "edge-agent/EdgeAgent/Protos/ingest.proto differs from the gateway's copy");
    }
}
