namespace LabGateway.Hl7;

public sealed record ValidationIssue(string Location, string Message);

/// <summary>
/// Structural checks an ORU^R01 must pass before it is mapped. They follow
/// the HL7 v2.5.1 ORU^R01 abstract message: MSH, PID, then one or more OBR,
/// each followed by its OBX results.
/// </summary>
public static class OruValidator
{
    private static readonly HashSet<string> ValueTypes = ["NM", "ST", "TX", "FT", "CE", "CWE", "SN"];
    private static readonly HashSet<string> ResultStatuses = ["F", "P", "C", "X", "R", "I", "D", "W"];

    public static IReadOnlyList<ValidationIssue> Validate(Hl7Message msg)
    {
        var issues = new List<ValidationIssue>();
        var msh = msg.Msh;

        if (msh.Get(9, 1) != "ORU" || msh.Get(9, 2) != "R01")
            issues.Add(new("MSH-9", $"Expected ORU^R01, got '{msh.Get(9, 1)}^{msh.Get(9, 2)}'."));
        if (msh.Get(10).Length == 0)
            issues.Add(new("MSH-10", "Message control id is required."));
        if (!msh.Get(12).StartsWith("2.", StringComparison.Ordinal))
            issues.Add(new("MSH-12", $"Unsupported HL7 version '{msh.Get(12)}'."));

        var pid = msg.First("PID");
        if (pid is null)
            issues.Add(new("PID", "A PID segment is required."));
        else if (pid.Get(3).Length == 0)
            issues.Add(new("PID-3", "A patient identifier is required."));

        if (!msg.All("OBR").Any())
            issues.Add(new("OBR", "At least one OBR segment is required."));

        var seenObr = false;
        var obxIndex = 0;
        foreach (var seg in msg.Segments)
        {
            if (seg.Id == "OBR") seenObr = true;
            if (seg.Id != "OBX") continue;
            obxIndex++;
            var loc = $"OBX[{obxIndex}]";
            if (!seenObr)
                issues.Add(new(loc, "OBX appears before any OBR."));
            var vt = seg.Get(2);
            if (!ValueTypes.Contains(vt))
                issues.Add(new($"{loc}-2", $"Unsupported value type '{vt}'."));
            if (seg.Get(3, 1).Length == 0)
                issues.Add(new($"{loc}-3", "Observation identifier is required."));
            if (vt == "NM" && seg.Get(5).Length > 0 &&
                !decimal.TryParse(seg.Get(5), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out _))
                issues.Add(new($"{loc}-5", $"NM value '{seg.Get(5)}' is not a number."));
            if (!ResultStatuses.Contains(seg.Get(11)))
                issues.Add(new($"{loc}-11", $"Unknown result status '{seg.Get(11)}'."));
        }

        return issues;
    }
}
