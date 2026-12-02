using System.Xml.Linq;
using Billing.Orders;
using Billing.Tiss;
using Billing.Tuss;

namespace Billing.Tests;

internal static class Fixtures
{
    public const string Header = "observation_id,patient_id,order_id,care_unit,loinc,test,value,unit,ref_low,ref_high,flag,status,collected_at,resulted_at";

    public static string Row(string order, string loinc) =>
        $"o,pat-SYNTHMRN-SYN000036,{order},Outpatient,{loinc},T,1,u,0,2,N,final,2026-11-10T07:54:00-03:00,2026-11-10T08:00:00-03:00";

    public static LabOrder Order(string orderId, params string[] loincs)
    {
        var lines = new List<string> { Header };
        lines.AddRange(loincs.Select(l => Row(orderId, l)));
        return OrderCsv.Parse(new StringReader(string.Join("\n", lines))).Single();
    }

    public static TussMap Map() => TussMap.Load(TussMap.DefaultPath);

    public static string SchemaDir => Path.Combine(AppContext.BaseDirectory, "schema");

    public static string Export => Path.Combine(AppContext.BaseDirectory, "analytics", "results.csv");

    public static XDocument Guide(params string[] loincs)
    {
        var order = Order("ORD00001", loincs);
        var map = Map();
        return GuideBuilder.Build(order, map.ProceduresFor(order), map);
    }

    public static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "billing-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }
}

public class GuideTests
{
    private static readonly XNamespace Ans = GuideBuilder.Ans;

    [Fact]
    public void Built_cbc_guide_validates_against_the_xsd()
    {
        var guide = Fixtures.Guide("718-7", "6690-2", "777-3");
        var item = Assert.Single(guide.Descendants(Ans + "procedimentoExecutado"));
        Assert.Equal("40304361", item.Descendants(Ans + "codigoProcedimento").Single().Value);
        Assert.Equal("22", item.Descendants(Ans + "codigoTabela").Single().Value);
        Assert.Empty(new TissSchema(Fixtures.SchemaDir).Validate(guide));
    }

    [Fact]
    public void Built_glucose_guide_validates_and_carries_its_code()
    {
        var guide = Fixtures.Guide("2345-7");
        Assert.Equal("40302040", guide.Descendants(Ans + "codigoProcedimento").Single().Value);
        Assert.Empty(new TissSchema(Fixtures.SchemaDir).Validate(guide));
    }

    [Fact]
    public void Hash_follows_the_rule_on_known_answers()
    {
        var a = XElement.Parse("<m><a>x</a><b>y</b><epilogo><hash>z</hash></epilogo></m>");
        Assert.Equal("3e44107170a520582ade522fa73c1d15", TissHash.Compute(a));

        var b = XElement.Parse("<m><a>x&#233;</a><epilogo><hash>z</hash></epilogo></m>");
        Assert.Equal("146c5662486ef2f1f6112086917787e4", TissHash.Compute(b));

        var guide = Fixtures.Guide("2345-7");
        var root = guide.Root!;
        var stored = root.Descendants(Ans + "hash").Single().Value;
        Assert.Equal(TissHash.Compute(root), stored);

        root.Descendants(Ans + "numeroCarteira").Single().Value = "9999999999999999";
        Assert.NotEqual(stored, TissHash.Compute(root));
    }

    [Fact]
    public void Guides_are_reproducible()
    {
        var order = Fixtures.Order("ORD00007", "718-7", "6690-2", "777-3");
        var map = Fixtures.Map();
        var procs = map.ProceduresFor(order);
        var first = GuideBuilder.Build(order, procs, map).ToString();
        var second = GuideBuilder.Build(order, procs, map).ToString();
        Assert.Equal(first, second);
    }
}
