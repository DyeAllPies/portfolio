using System.Xml.Linq;
using Billing.Tiss;
using Billing.Tuss;

namespace Billing.Tests;

public class CliTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = Cli.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void All_400_orders_become_valid_guides()
    {
        var dir = Fixtures.TempDir();
        try
        {
            var (code, output, _) = Run("--orders", Fixtures.Export, "--out", dir,
                "--tuss", TussMap.DefaultPath, "--schema", Fixtures.SchemaDir);

            Assert.Equal(0, code);
            Assert.Contains("400 orders, 400 guides written, 0 rejected", output);
            var files = Directory.GetFiles(dir, "*.xml");
            Assert.Equal(400, files.Length);
            var schema = new TissSchema(Fixtures.SchemaDir);
            foreach (var f in files)
                Assert.Empty(schema.Validate(XDocument.Load(f)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Unmapped_test_rejects_that_order_only_and_exits_1()
    {
        var dir = Fixtures.TempDir();
        try
        {
            var csv = Path.Combine(dir, "orders.csv");
            File.WriteAllText(csv, string.Join("\n",
                Fixtures.Header, Fixtures.Row("ORD00001", "2345-7"), Fixtures.Row("ORD00002", "9999-9")));
            var outDir = Path.Combine(dir, "out");

            var (code, output, _) = Run("--orders", csv, "--out", outDir,
                "--tuss", TussMap.DefaultPath, "--schema", Fixtures.SchemaDir);

            Assert.Equal(1, code);
            Assert.Contains("1 guides written, 1 rejected", output);
            Assert.Contains("REJECTED ORD00002", output);
            Assert.Contains("9999-9", output);
            Assert.Equal("ORD00001.xml", Path.GetFileName(Assert.Single(Directory.GetFiles(outDir))));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Order_id_that_is_not_a_plain_file_name_is_rejected_and_writes_nothing_outside_out()
    {
        var dir = Fixtures.TempDir();
        try
        {
            var csv = Path.Combine(dir, "orders.csv");
            File.WriteAllText(csv, string.Join("\n",
                Fixtures.Header, Fixtures.Row("../x", "2345-7"), Fixtures.Row("a/b", "2345-7")));
            var outDir = Path.Combine(dir, "sub", "out");

            var (code, output, _) = Run("--orders", csv, "--out", outDir,
                "--tuss", TussMap.DefaultPath, "--schema", Fixtures.SchemaDir);

            Assert.Equal(1, code);
            Assert.Contains("0 guides written, 2 rejected", output);
            Assert.Contains("REJECTED ../x", output);
            Assert.Contains("REJECTED a/b", output);
            Assert.Empty(Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Out_directory_with_a_trailing_separator_still_writes_every_guide()
    {
        var dir = Fixtures.TempDir();
        try
        {
            var outDir = Path.Combine(dir, "out") + Path.DirectorySeparatorChar;
            var (code, output, _) = Run("--orders", Fixtures.Export, "--out", outDir,
                "--tuss", TussMap.DefaultPath, "--schema", Fixtures.SchemaDir);

            Assert.Equal(0, code);
            Assert.Contains("400 orders, 400 guides written, 0 rejected", output);
            Assert.Equal(400, Directory.GetFiles(Path.Combine(dir, "out"), "*.xml").Length);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Out_path_that_is_an_existing_file_returns_2_with_a_message()
    {
        var dir = Fixtures.TempDir();
        try
        {
            var csv = Path.Combine(dir, "orders.csv");
            File.WriteAllText(csv, string.Join("\n", Fixtures.Header, Fixtures.Row("ORD00001", "2345-7")));
            var (code, _, err) = Run("--orders", csv, "--out", csv,
                "--tuss", TussMap.DefaultPath, "--schema", Fixtures.SchemaDir);

            Assert.Equal(2, code);
            Assert.False(string.IsNullOrWhiteSpace(err));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Usage_error_returns_2()
    {
        var (code, _, err) = Run("--bogus");
        Assert.Equal(2, code);
        Assert.Contains("--bogus", err);
    }
}
