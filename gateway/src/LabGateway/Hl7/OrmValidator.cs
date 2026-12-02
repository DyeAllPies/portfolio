namespace LabGateway.Hl7;

/// <summary>Structural checks an ORM^O01 imaging order must pass before it is mapped.</summary>
public static class OrmValidator
{
    public static IReadOnlyList<ValidationIssue> Validate(Hl7Message msg)
    {
        var issues = new List<ValidationIssue>();
        var msh = msg.Msh;

        if (msh.Get(9, 1) != "ORM" || msh.Get(9, 2) != "O01")
            issues.Add(new("MSH-9", $"Expected ORM^O01, got '{msh.Get(9, 1)}^{msh.Get(9, 2)}'."));
        if (msh.Get(10).Length == 0)
            issues.Add(new("MSH-10", "Message control id is required."));
        if (!msh.Get(12).StartsWith("2.", StringComparison.Ordinal))
            issues.Add(new("MSH-12", $"Unsupported HL7 version '{msh.Get(12)}'."));

        var pid = msg.First("PID");
        if (pid is null)
            issues.Add(new("PID", "A PID segment is required."));
        else if (pid.Get(3).Length == 0)
            issues.Add(new("PID-3", "A patient identifier is required."));

        var orc = msg.First("ORC");
        if (orc is null)
            issues.Add(new("ORC", "An ORC segment is required."));
        else if (orc.Get(1).Length == 0)
            issues.Add(new("ORC-1", "An order control code is required."));

        var obr = msg.First("OBR");
        if (obr is null)
            issues.Add(new("OBR", "An OBR segment is required."));
        else
        {
            if (obr.Get(3).Length == 0)
                issues.Add(new("OBR-3", "A filler order number (the accession) is required."));
            if (obr.Get(4, 1).Length == 0)
                issues.Add(new("OBR-4", "A universal service code is required."));
        }

        return issues;
    }
}
