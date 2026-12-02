using System.Globalization;
using System.Text.RegularExpressions;

namespace Billing.Tiss;

/// <summary>Fixed, visibly fake parties for the guides. No real operator, laboratory or person.</summary>
public static class SyntheticParties
{
    public record Beneficiary(string CardNumber, string Name);

    public record Provider(string Cnes, string Name, string ProviderCode);

    public record Operator(string AnsRegistry, string Name);

    public static Provider Lab { get; } =
        new("0000000", "LABORATORIO SINTETICO", "00000000000000");

    public static Operator Payer { get; } = new("000000", "OPERADORA SINTETICA");

    public static Beneficiary ForPatient(string patientId)
    {
        var m = Regex.Match(patientId, @"SYN(\d+)");
        if (!m.Success) throw new ArgumentException($"patient id '{patientId}' has no SYN number");
        var n = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        return new Beneficiary(n.ToString("D16", CultureInfo.InvariantCulture), $"PACIENTE SINTETICO {n}");
    }
}
