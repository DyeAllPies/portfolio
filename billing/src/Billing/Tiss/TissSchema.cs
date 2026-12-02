using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace Billing.Tiss;

/// <summary>Serves a requested URI only by its last path segment, from the schema directory.</summary>
public class SchemaDirResolver : XmlResolver
{
    private readonly string _dir;

    public SchemaDirResolver(string schemaDir) => _dir = Path.GetFullPath(schemaDir);

    public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
    {
        var name = Uri.UnescapeDataString(Path.GetFileName(absoluteUri.AbsolutePath.TrimEnd('/')));
        var path = Path.Combine(_dir, name);
        if (name.Length == 0 || name != Path.GetFileName(name) || !File.Exists(path))
            throw new FileNotFoundException($"schema file '{name}' is not in the schema directory", name);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }
}

public class TissSchema
{
    public const string MainSchema = "tissV4_03_00.xsd";
    private readonly XmlSchemaSet _set = new();

    public TissSchema(string schemaDir)
    {
        var resolver = new SchemaDirResolver(schemaDir);
        _set.XmlResolver = resolver;
        var errors = new List<string>();
        _set.ValidationEventHandler += (_, e) => errors.Add(e.Message);
        var main = Path.Combine(Path.GetFullPath(schemaDir), MainSchema);
        var settings = new XmlReaderSettings { XmlResolver = resolver, DtdProcessing = DtdProcessing.Ignore };
        using (var reader = XmlReader.Create(new Uri(main).AbsoluteUri, settings))
            _set.Add(null, reader);
        _set.Compile();
        if (errors.Count > 0)
            throw new InvalidOperationException("schema did not compile: " + errors[0]);
    }

    public IReadOnlyList<string> Validate(XDocument guide)
    {
        var errors = new List<string>();
        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
            Schemas = _set,
            ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings,
            XmlResolver = null,
        };
        settings.ValidationEventHandler += (sender, e) =>
        {
            var line = e.Exception?.LineNumber ?? 0;
            var col = e.Exception?.LinePosition ?? 0;
            errors.Add($"{line}, {col}: {e.Message}");
        };
        using var text = new StringReader(guide.ToString(SaveOptions.None));
        using var reader = XmlReader.Create(text, settings);
        while (reader.Read()) { }
        return errors;
    }
}
