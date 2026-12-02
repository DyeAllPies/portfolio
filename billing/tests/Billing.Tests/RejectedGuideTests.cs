using System.Xml.Linq;
using Billing.Tiss;

namespace Billing.Tests;

public class RejectedGuideTests
{
    private static readonly XNamespace Ans = GuideBuilder.Ans;

    [Fact]
    public void Guide_with_a_malformed_code_is_rejected_with_the_xsd_message()
    {
        var guide = Fixtures.Guide("2345-7");
        // codigoProcedimento is st_texto10: 1 to 10 characters
        guide.Descendants(Ans + "codigoProcedimento").Single().Value = "12345678901";

        var errors = new TissSchema(Fixtures.SchemaDir).Validate(guide);

        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.Contains("codigoProcedimento"));
    }

    [Fact]
    public void Guide_with_a_table_outside_the_enumeration_is_rejected()
    {
        var guide = Fixtures.Guide("2345-7");
        guide.Descendants(Ans + "codigoTabela").Single().Value = "x";

        var errors = new TissSchema(Fixtures.SchemaDir).Validate(guide);

        Assert.Contains(errors, e => e.Contains("codigoTabela"));
    }

    [Fact]
    public void Guide_missing_a_required_element_is_rejected()
    {
        var guide = Fixtures.Guide("2345-7");
        guide.Descendants(Ans + "numeroGuiaPrestador").Single().Remove();

        var errors = new TissSchema(Fixtures.SchemaDir).Validate(guide);

        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.Contains("numeroGuiaPrestador"));
    }

    [Fact]
    public void Resolver_serves_only_the_schema_directory()
    {
        var dir = Fixtures.TempDir();
        var outside = Fixtures.TempDir();
        try
        {
            foreach (var f in Directory.GetFiles(Fixtures.SchemaDir))
                File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
            var resolver = new SchemaDirResolver(dir);

            using (var s = (Stream)resolver.GetEntity(
                       new Uri("http://example.invalid/xmldsig-core-schema.xsd"), null, typeof(Stream))!)
            {
                Assert.True(s.Length > 0);
            }

            var other = Path.Combine(outside, "outside-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(other, "outside");
            Assert.Throws<FileNotFoundException>(
                () => resolver.GetEntity(new Uri(other), null, typeof(Stream)));

            var empty = Fixtures.TempDir();
            try { Assert.ThrowsAny<Exception>(() => new TissSchema(empty)); }
            finally { Directory.Delete(empty, true); }
        }
        finally
        {
            Directory.Delete(dir, true);
            Directory.Delete(outside, true);
        }
    }
}
