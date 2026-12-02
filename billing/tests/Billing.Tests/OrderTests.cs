using Billing.Orders;
using Billing.Tuss;

namespace Billing.Tests;

public class OrderTests
{
    private const string Header = "observation_id,patient_id,order_id,care_unit,loinc,test,value,unit,ref_low,ref_high,flag,status,collected_at,resulted_at";

    private static string Row(string order, string loinc) =>
        $"o,pat-1,{order},Outpatient,{loinc},T,1,u,0,2,N,final,2026-11-10T07:54:00-03:00,2026-11-10T08:00:00-03:00";

    private static LabOrder One(params string[] loincs)
    {
        var lines = new List<string> { Header };
        lines.AddRange(loincs.Select(l => Row("ORD1", l)));
        return OrderCsv.Parse(new StringReader(string.Join("\n", lines))).Single();
    }

    private static TussMap Map() => TussMap.Load(TussMap.DefaultPath);

    private static string Export() => Path.Combine(AppContext.BaseDirectory, "analytics", "results.csv");

    [Fact]
    public void Reads_400_orders_and_956_tests_from_the_committed_export()
    {
        var orders = OrderCsv.Read(Export());
        Assert.Equal(400, orders.Count);
        Assert.Equal(956, orders.Sum(o => o.Tests.Count));
        Assert.Equal(278, orders.Count(o => o.Tests.Count == 3));
        Assert.Equal(122, orders.Count(o => o.Tests.Count == 1));
    }

    [Fact]
    public void Missing_column_is_a_format_error_naming_it()
    {
        var csv = "order_id,patient_id,care_unit,test,collected_at\nORD1,p,Outpatient,T,2026-11-10T07:54:00-03:00\n";
        var ex = Assert.Throws<FormatException>(() => OrderCsv.Parse(new StringReader(csv)));
        Assert.Contains("loinc", ex.Message);
    }

    [Fact]
    public void Cbc_loincs_map_to_one_hemograma_procedure()
    {
        var procs = Map().ProceduresFor(One("718-7", "6690-2", "777-3"));
        Assert.Equal("40304361", Assert.Single(procs).Code);
    }

    [Fact]
    public void Glucose_maps_to_its_own_code()
    {
        var procs = Map().ProceduresFor(One("2345-7"));
        Assert.Equal("40302040", Assert.Single(procs).Code);
    }

    [Fact]
    public void Unmapped_loinc_is_rejected_with_its_code()
    {
        var ex = Assert.Throws<UnmappedTestException>(() => Map().ProceduresFor(One("9999-9")));
        Assert.Equal("9999-9", ex.Loinc);
    }

    [Fact]
    public void Table_version_and_source_are_read_from_the_map()
    {
        var map = Map();
        Assert.Equal("202611", map.TableVersion);
        Assert.StartsWith("https://www.ans.gov.br/", map.SourceUrl);
    }

    [Fact]
    public void Every_loinc_in_the_export_has_a_tuss_code()
    {
        var orders = OrderCsv.Read(Export());
        var map = Map();
        foreach (var o in orders)
            Assert.Single(map.ProceduresFor(o));
    }
}
