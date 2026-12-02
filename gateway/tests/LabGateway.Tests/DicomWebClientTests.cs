using System.Net;
using LabGateway.Imaging;

namespace LabGateway.Tests;

public class DicomWebClientTests
{
    private sealed class Stub(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Seen;
        protected override System.Threading.Tasks.Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Seen = request;
            if (!request.Headers.Accept.Any(a => a.MediaType == "application/dicom+json"))
                throw new InvalidOperationException("Accept must be application/dicom+json.");
            return System.Threading.Tasks.Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private static DicomWebClient Client(Stub stub, string root = "http://pacs:8042/dicom-web") =>
        new(new HttpClient(stub) { BaseAddress = new Uri(root) });

    [Fact]
    public async System.Threading.Tasks.Task Client_asks_for_dicom_json_and_parses()
    {
        var stub = new Stub(HttpStatusCode.OK,
            """[{"0020000D":{"vr":"UI","Value":["2.25.1"]},"00100020":{"vr":"LO","Value":["P1"]}}]""");
        var studies = await Client(stub).StudiesAsync(default);
        Assert.Equal("2.25.1", Assert.Single(studies).Uid);
        Assert.Contains(stub.Seen!.Headers.Accept, a => a.MediaType == "application/dicom+json");
        Assert.Equal("/dicom-web/studies", stub.Seen.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async System.Threading.Tasks.Task Client_204_is_empty()
    {
        Assert.Empty(await Client(new Stub(HttpStatusCode.NoContent, "")).StudiesAsync(default));
        Assert.Empty(await Client(new Stub(HttpStatusCode.NoContent, "")).SeriesAsync("2.25.1", default));
    }

    [Fact]
    public async System.Threading.Tasks.Task Client_error_status_throws()
    {
        var ex = await Assert.ThrowsAsync<DicomWebException>(
            () => Client(new Stub(HttpStatusCode.InternalServerError, "boom")).StudiesAsync(default));
        Assert.Contains("500", ex.Message);
    }

    [Fact]
    public async System.Threading.Tasks.Task Series_url_escapes_the_uid()
    {
        var stub = new Stub(HttpStatusCode.OK, """[{"0020000E":{"vr":"UI","Value":["2.25.1.1"]}}]""");
        var series = await Client(stub).SeriesAsync("2.25.1/x y", default);
        Assert.Equal("2.25.1.1", Assert.Single(series).Uid);
        Assert.EndsWith("/dicom-web/studies/2.25.1%2Fx%20y/series", stub.Seen!.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async System.Threading.Tasks.Task Series_path_is_studies_uid_series()
    {
        var stub = new Stub(HttpStatusCode.OK, "[]");
        await Client(stub, "http://pacs:8042/dicom-web/").SeriesAsync("2.25.1", default);
        Assert.Equal("/dicom-web/studies/2.25.1/series", stub.Seen!.RequestUri!.AbsolutePath);
        Assert.Contains(stub.Seen.Headers.Accept, a => a.MediaType == "application/dicom+json");
    }
}
