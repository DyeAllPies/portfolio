using System.Globalization;
using System.Text.Json;

namespace LabGateway.Imaging;

public sealed record DicomStudy(string Uid, string PatientId, string? Issuer, string? Accession, string? Date,
    string? Time, string? Description, IReadOnlyList<string> Modalities, int? NumberOfSeries, int? NumberOfInstances);

public sealed record DicomSeries(string Uid, string? Modality, int? Number, string? Description, int? NumberOfInstances);

/// <summary>Reads DICOM JSON (PS3.18 F.2) as QIDO-RS returns it: objects keyed by 8 hex digits.</summary>
public static class DicomJson
{
    public static IReadOnlyList<DicomStudy> ParseStudies(string json)
    {
        var list = new List<DicomStudy>();
        foreach (var item in Items(json))
        {
            var uid = Text(item, "0020000D");
            var pid = Text(item, "00100020");
            if (uid is null || pid is null) continue;
            list.Add(new DicomStudy(uid, pid, Text(item, "00100021"), Text(item, "00080050"),
                Text(item, "00080020"), Text(item, "00080030"), Text(item, "00081030"),
                Values(item, "00080061"), Int(item, "00201206"), Int(item, "00201208")));
        }
        return list;
    }

    public static IReadOnlyList<DicomSeries> ParseSeries(string json)
    {
        var list = new List<DicomSeries>();
        foreach (var item in Items(json))
        {
            var uid = Text(item, "0020000E");
            if (uid is null) continue;
            list.Add(new DicomSeries(uid, Text(item, "00080060"), Int(item, "00200011"),
                Text(item, "0008103E"), Int(item, "00201209")));
        }
        return list;
    }

    private static List<JsonElement> Items(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
        return doc.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)
            .Select(e => e.Clone()).ToList();
    }

    private static JsonElement? Value(JsonElement item, string tag)
    {
        foreach (var p in item.EnumerateObject())
        {
            if (!string.Equals(p.Name, tag, StringComparison.OrdinalIgnoreCase)) continue;
            if (p.Value.ValueKind != JsonValueKind.Object) return null;
            return p.Value.TryGetProperty("Value", out var v) ? v : null;
        }
        return null;
    }

    private static string? Scalar(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString() is { Length: > 0 } s ? s : null,
        JsonValueKind.Number => e.GetRawText(),
        _ => null,
    };

    private static string? Text(JsonElement item, string tag) =>
        Value(item, tag) is { ValueKind: JsonValueKind.Array } a && a.GetArrayLength() > 0 ? Scalar(a[0]) : null;

    private static IReadOnlyList<string> Values(JsonElement item, string tag) =>
        Value(item, tag) is { ValueKind: JsonValueKind.Array } a
            ? a.EnumerateArray().Select(Scalar).OfType<string>().ToList()
            : [];

    private static int? Int(JsonElement item, string tag) =>
        Text(item, tag) is { } s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
}
