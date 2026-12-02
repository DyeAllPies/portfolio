using System.Net;
using System.Net.Http.Headers;

namespace LabGateway.Imaging;

public sealed class DicomWebException(string message) : Exception(message);

public interface IDicomWebClient
{
    System.Threading.Tasks.Task<IReadOnlyList<DicomStudy>> StudiesAsync(CancellationToken ct);
    System.Threading.Tasks.Task<IReadOnlyList<DicomSeries>> SeriesAsync(string studyUid, CancellationToken ct);
}

/// <summary>QIDO-RS over an HttpClient whose BaseAddress is the DICOMweb root.</summary>
public sealed class DicomWebClient : IDicomWebClient
{
    private readonly HttpClient _http;

    public DicomWebClient(HttpClient http)
    {
        _http = http;
        if (_http.BaseAddress is { } b && !b.AbsoluteUri.EndsWith('/'))
            _http.BaseAddress = new Uri(b.AbsoluteUri + "/");
    }

    public async System.Threading.Tasks.Task<IReadOnlyList<DicomStudy>> StudiesAsync(CancellationToken ct) =>
        await GetAsync("studies", DicomJson.ParseStudies, ct);

    public async System.Threading.Tasks.Task<IReadOnlyList<DicomSeries>> SeriesAsync(string studyUid, CancellationToken ct) =>
        await GetAsync($"studies/{Uri.EscapeDataString(studyUid)}/series", DicomJson.ParseSeries, ct);

    private async System.Threading.Tasks.Task<IReadOnlyList<T>> GetAsync<T>(string path,
        Func<string, IReadOnlyList<T>> parse, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dicom+json"));
        using var res = await _http.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.NoContent) return [];
        if (res.StatusCode != HttpStatusCode.OK)
            throw new DicomWebException($"PACS answered {(int)res.StatusCode} for GET {path}.");
        return parse(await res.Content.ReadAsStringAsync(ct));
    }
}
