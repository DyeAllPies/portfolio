namespace LabGateway.Hl7;

/// <summary>
/// A parsed HL7 v2 message (ER7 "pipe" encoding). The parser reads the
/// encoding characters from MSH-1 and MSH-2 instead of assuming the defaults,
/// accepts CR, LF or CRLF segment terminators, and resolves the standard
/// escape sequences (\F\ \S\ \T\ \R\ \E\) in component values.
/// </summary>
public sealed class Hl7Message
{
    public Hl7Encoding Encoding { get; }
    public IReadOnlyList<Hl7Segment> Segments { get; }

    private Hl7Message(Hl7Encoding encoding, IReadOnlyList<Hl7Segment> segments)
    {
        Encoding = encoding;
        Segments = segments;
    }

    public static Hl7Message Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new Hl7ParseException("The message is empty.");

        var lines = text
            .Replace("\r\n", "\r")
            .Replace('\n', '\r')
            .Split('\r', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        var first = lines[0];
        if (!first.StartsWith("MSH", StringComparison.Ordinal) || first.Length < 8)
            throw new Hl7ParseException("The message must start with an MSH segment.");

        var encoding = new Hl7Encoding(
            Field: first[3],
            Component: first[4],
            Repetition: first[5],
            Escape: first[6],
            Subcomponent: first[7]);

        var segments = lines.Select(l => Hl7Segment.Parse(l, encoding)).ToList();
        return new Hl7Message(encoding, segments);
    }

    public Hl7Segment Msh => Segments[0];

    public IEnumerable<Hl7Segment> All(string id) =>
        Segments.Where(s => s.Id == id);

    public Hl7Segment? First(string id) =>
        Segments.FirstOrDefault(s => s.Id == id);
}

public sealed record Hl7Encoding(char Field, char Component, char Repetition, char Escape, char Subcomponent)
{
    public string Unescape(string value)
    {
        if (value.IndexOf(Escape) < 0) return value;
        var sb = new System.Text.StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != Escape) { sb.Append(value[i]); continue; }
            var end = value.IndexOf(Escape, i + 1);
            if (end < 0) { sb.Append(value, i, value.Length - i); break; }
            var code = value.Substring(i + 1, end - i - 1);
            sb.Append(code switch
            {
                "F" => Field.ToString(),
                "S" => Component.ToString(),
                "T" => Subcomponent.ToString(),
                "R" => Repetition.ToString(),
                "E" => Escape.ToString(),
                _ => value.Substring(i, end - i + 1), // unknown escapes pass through
            });
            i = end;
        }
        return sb.ToString();
    }
}

/// <summary>One segment. Field numbers follow the HL7 standard: for MSH,
/// MSH-1 is the field separator itself and MSH-2 the encoding characters.</summary>
public sealed class Hl7Segment
{
    private readonly string[] _fields;
    private readonly Hl7Encoding _enc;

    public string Id { get; }

    private Hl7Segment(string id, string[] fields, Hl7Encoding enc)
    {
        Id = id;
        _fields = fields;
        _enc = enc;
    }

    internal static Hl7Segment Parse(string line, Hl7Encoding enc)
    {
        var parts = line.Split(enc.Field);
        var id = parts[0];
        if (id.Length != 3)
            throw new Hl7ParseException($"Bad segment id '{id}'.");

        string[] fields;
        if (id == "MSH")
        {
            // parts[1] is MSH-2; insert MSH-1 (the separator) so index == field number.
            fields = new string[parts.Length + 1];
            fields[0] = id;
            fields[1] = enc.Field.ToString();
            Array.Copy(parts, 1, fields, 2, parts.Length - 1);
        }
        else
        {
            fields = parts;
        }
        return new Hl7Segment(id, fields, enc);
    }

    public int FieldCount => _fields.Length - 1;

    /// <summary>The raw field (all repetitions), or empty.</summary>
    public string Raw(int field) =>
        field >= 0 && field < _fields.Length ? _fields[field] : string.Empty;

    /// <summary>Field n, component c (1-based), first repetition, unescaped.</summary>
    public string Get(int field, int component = 1, int repetition = 1)
    {
        var raw = Raw(field);
        if (raw.Length == 0) return string.Empty;
        if (Id == "MSH" && field <= 2) return raw;

        var reps = raw.Split(_enc.Repetition);
        if (repetition < 1 || repetition > reps.Length) return string.Empty;
        var comps = reps[repetition - 1].Split(_enc.Component);
        if (component < 1 || component > comps.Length) return string.Empty;
        var value = comps[component - 1];
        var sub = value.IndexOf(_enc.Subcomponent);
        if (sub >= 0) value = value[..sub];
        return _enc.Unescape(value);
    }

    public int Repetitions(int field)
    {
        var raw = Raw(field);
        return raw.Length == 0 ? 0 : raw.Split(_enc.Repetition).Length;
    }
}

public sealed class Hl7ParseException(string message) : Exception(message);
