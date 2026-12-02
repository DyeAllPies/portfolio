namespace LabGateway.Hl7;

/// <summary>Builds an HL7 v2 ACK (MSH + MSA, plus ERR rows on error).</summary>
public static class AckBuilder
{
    /// <param name="code">AA accepted, AE application error, AR rejected.</param>
    public static string Build(Hl7Message? original, string code, IEnumerable<ValidationIssue>? issues = null,
        DateTimeOffset? now = null)
    {
        var ts = (now ?? DateTimeOffset.UtcNow).ToString("yyyyMMddHHmmss");
        var msh = original?.Msh;
        var controlId = msh?.Get(10) ?? "";
        var event_ = msh?.Get(9, 2) is { Length: > 0 } ev ? ev : "R01";
        var version = msh?.Get(12) is { Length: > 0 } v ? v : "2.5.1";

        // The ACK goes back to the sender: swap sending and receiving app/facility.
        var lines = new List<string>
        {
            string.Join('|', "MSH", "^~\\&", msh?.Raw(5) ?? "", msh?.Raw(6) ?? "",
                msh?.Raw(3) ?? "", msh?.Raw(4) ?? "", ts, "", $"ACK^{event_}^ACK", $"ACK{ts}", "P", version),
            string.Join('|', "MSA", code, controlId),
        };
        foreach (var issue in issues ?? [])
            lines.Add(string.Join('|', "ERR", "", issue.Location, "", "E", "", "", "",
                issue.Message.Replace("|", " ")));
        return string.Join('\r', lines) + "\r";
    }
}
