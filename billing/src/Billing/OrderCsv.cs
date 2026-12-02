using System.Globalization;
using System.Text;

namespace Billing.Orders;

public static class OrderCsv
{
    private static readonly string[] Needed =
        { "order_id", "patient_id", "care_unit", "loinc", "test", "collected_at" };

    public static IReadOnlyList<LabOrder> Read(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8);
        return Parse(reader);
    }

    public static IReadOnlyList<LabOrder> Parse(TextReader reader)
    {
        var headerLine = reader.ReadLine() ?? throw new FormatException("line 1: empty input");
        var header = Split(headerLine);
        var col = new Dictionary<string, int>();
        foreach (var name in Needed)
        {
            var i = Array.IndexOf(header, name);
            if (i < 0) throw new FormatException($"line 1: missing column '{name}'");
            col[name] = i;
        }
        var width = col.Values.Max() + 1;

        var order = new List<string>();
        var heads = new Dictionary<string, (string Patient, string Unit, DateTimeOffset At)>();
        var tests = new Dictionary<string, List<LabTest>>();

        var lineNo = 1;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            lineNo++;
            if (line.Length == 0) continue;
            var f = Split(line);
            if (f.Length < width)
            {
                var missing = Needed.First(n => col[n] >= f.Length);
                throw new FormatException($"line {lineNo}: too few fields, no value for column '{missing}'");
            }
            var id = f[col["order_id"]];
            if (!tests.TryGetValue(id, out var list))
            {
                if (!DateTimeOffset.TryParse(f[col["collected_at"]], CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var at))
                    throw new FormatException($"line {lineNo}: column 'collected_at' is not a timestamp");
                list = new List<LabTest>();
                tests[id] = list;
                order.Add(id);
                heads[id] = (f[col["patient_id"]], f[col["care_unit"]], at);
            }
            list.Add(new LabTest(f[col["loinc"]], f[col["test"]]));
        }

        return order
            .Select(id => new LabOrder(id, heads[id].Patient, heads[id].Unit, heads[id].At, tests[id]))
            .ToList();
    }

    internal static string[] Split(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else quoted = false;
                }
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields.ToArray();
    }
}
