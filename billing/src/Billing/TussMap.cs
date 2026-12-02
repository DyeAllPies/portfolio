using System.Text;
using Billing.Orders;

namespace Billing.Tuss;

public record TussProcedure(string Code, string Description);

public class UnmappedTestException : Exception
{
    public string Loinc { get; }

    public UnmappedTestException(string loinc)
        : base($"no TUSS code for LOINC {loinc}")
    {
        Loinc = loinc;
    }
}

public class TussMap
{
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "data", "tuss-map.csv");

    private readonly Dictionary<string, TussProcedure> _byLoinc;

    public string TableVersion { get; }
    public string SourceUrl { get; }

    private TussMap(string version, string source, Dictionary<string, TussProcedure> byLoinc)
    {
        TableVersion = version;
        SourceUrl = source;
        _byLoinc = byLoinc;
    }

    public static TussMap Load(string path)
    {
        string? version = null, source = null;
        var map = new Dictionary<string, TussProcedure>();
        var sawHeader = false;
        var lineNo = 0;
        foreach (var raw in File.ReadLines(path, Encoding.UTF8))
        {
            lineNo++;
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                var body = line.TrimStart('#').Trim();
                if (body.StartsWith("tuss-table-version:")) version = body["tuss-table-version:".Length..].Trim();
                else if (body.StartsWith("source:")) source = body["source:".Length..].Trim();
                continue;
            }
            if (!sawHeader)
            {
                if (line != "loinc,tuss_code,tuss_description")
                    throw new FormatException($"line {lineNo}: unexpected header");
                sawHeader = true;
                continue;
            }
            var f = OrderCsv.Split(line);
            if (f.Length < 3) throw new FormatException($"line {lineNo}: too few fields");
            map[f[0]] = new TussProcedure(f[1], f[2]);
        }
        if (string.IsNullOrEmpty(version)) throw new FormatException("missing '# tuss-table-version:' line");
        if (string.IsNullOrEmpty(source)) throw new FormatException("missing '# source:' line");
        return new TussMap(version, source, map);
    }

    public IReadOnlyList<TussProcedure> ProceduresFor(LabOrder order)
    {
        var result = new List<TussProcedure>();
        foreach (var t in order.Tests)
        {
            if (!_byLoinc.TryGetValue(t.Loinc, out var p)) throw new UnmappedTestException(t.Loinc);
            if (!result.Any(r => r.Code == p.Code)) result.Add(p);
        }
        return result;
    }
}
