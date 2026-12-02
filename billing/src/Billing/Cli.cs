using System.Text;
using System.Xml;
using Billing.Orders;
using Billing.Tiss;
using Billing.Tuss;

namespace Billing;

public static class Cli
{
    private const string Usage =
        "usage: Billing [--orders <csv>] [--out <dir>] [--tuss <csv>] [--schema <dir>]";

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        string orders = Path.Combine("analytics", "results.csv");
        string outDir = Path.Combine("billing", "out");
        string tuss = TussMap.DefaultPath;
        string schema = Path.Combine(AppContext.BaseDirectory, "schema");

        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            if (name is not ("--orders" or "--out" or "--tuss" or "--schema"))
            {
                error.WriteLine($"unknown option '{name}'");
                error.WriteLine(Usage);
                return 2;
            }
            if (i + 1 >= args.Length)
            {
                error.WriteLine($"option '{name}' needs a value");
                error.WriteLine(Usage);
                return 2;
            }
            var value = args[++i];
            switch (name)
            {
                case "--orders": orders = value; break;
                case "--out": outDir = value; break;
                case "--tuss": tuss = value; break;
                default: schema = value; break;
            }
        }

        IReadOnlyList<LabOrder> all;
        TussMap map;
        TissSchema validator;
        try
        {
            if (!File.Exists(orders)) throw new FileNotFoundException($"orders file not found: {orders}");
            if (!File.Exists(tuss)) throw new FileNotFoundException($"TUSS map not found: {tuss}");
            if (!Directory.Exists(schema)) throw new FileNotFoundException($"schema directory not found: {schema}");
            all = OrderCsv.Read(orders);
            map = TussMap.Load(tuss);
            validator = new TissSchema(schema);
        }
        catch (Exception ex) when (ex is IOException or FormatException or InvalidOperationException
                                       or UnauthorizedAccessException or XmlException)
        {
            error.WriteLine(ex.Message);
            return 2;
        }

        try
        {
            Directory.CreateDirectory(outDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine(ex.Message);
            return 2;
        }
        var outRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outDir));
        var written = 0;
        var rejected = new List<string>();
        foreach (var order in all)
        {
            try
            {
                var procedures = map.ProceduresFor(order);
                var guide = GuideBuilder.Build(order, procedures, map);
                var problems = validator.Validate(guide);
                if (problems.Count > 0)
                {
                    var more = problems.Count > 1 ? $" (+{problems.Count - 1} more)" : "";
                    rejected.Add($"REJECTED {order.OrderId}: {problems[0]}{more}");
                    continue;
                }
                var target = Path.GetFullPath(Path.Combine(outRoot, order.OrderId + ".xml"));
                if (Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(target) ?? "") != outRoot)
                    throw new InvalidOperationException($"order id '{order.OrderId}' is not a plain file name");
                Write(guide, target);
                written++;
            }
            catch (Exception ex)
            {
                rejected.Add($"REJECTED {order.OrderId}: {ex.Message}");
            }
        }

        output.WriteLine($"{all.Count} orders, {written} guides written, {rejected.Count} rejected");
        foreach (var line in rejected) output.WriteLine(line);
        return rejected.Count == 0 ? 0 : 1;
    }

    private static void Write(System.Xml.Linq.XDocument guide, string path)
    {
        var settings = new XmlWriterSettings { Encoding = Encoding.Latin1, Indent = true };
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = XmlWriter.Create(stream, settings);
        guide.Save(writer);
    }
}
