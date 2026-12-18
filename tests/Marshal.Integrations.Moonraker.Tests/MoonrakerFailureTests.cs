using System.Net;
using Marshal.Abstractions;
using Marshal.Abstractions.Printers;
using Microsoft.Extensions.Options;

namespace Marshal.Integrations.Moonraker.Tests;

public sealed class MoonrakerFailureTests
{
    private const string WebcamList = """{"result":{"webcams":[{"name":"main","enabled":true,"snapshot_url":"/snap","stream_url":"/stream"}]}}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_Proxy502Html_ReportsHttp502()
    {
        Result<PrinterWebcam> result = await Webcams(_ => Respond(HttpStatusCode.BadGateway, "<html>Bad gateway</html>", "text/html")).FindAsync("voron", Ct);

        Assert.Equal("printer.command_failed", result.Error.Code);
        Assert.Contains("HTTP 502", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_ArrayRoot_ReportsUnreadable()
    {
        Result<PrinterWebcam> result = await Webcams(_ => Respond(HttpStatusCode.OK, "[]")).FindAsync("voron", Ct);

        Assert.Equal("printer.command_failed", result.Error.Code);
        Assert.Contains("unreadable", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_Timeout_IsNotOffline()
    {
        Result<PrinterWebcam> result = await Webcams(_ => throw new TaskCanceledException("timeout")).FindAsync("voron", Ct);

        Assert.NotEqual("printer.offline", result.Error.Code);
        Assert.Contains("in time", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_InvalidResponse_IsNotOffline()
    {
        Result<PrinterWebcam> result = await Webcams(_ => throw new HttpRequestException(HttpRequestError.InvalidResponse, "bad")).FindAsync("voron", Ct);

        Assert.NotEqual("printer.offline", result.Error.Code);
        Assert.Contains("InvalidResponse", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_ConnectionRefused_IsOffline()
    {
        Result<PrinterWebcam> result = await Webcams(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")).FindAsync("voron", Ct);

        Assert.Equal("printer.offline", result.Error.Code);
    }

    [Fact]
    public async Task Stream_Timeout_SnapshotFailedNotThrown()
    {
        MoonrakerWebcams webcams = Webcams(request => request.RequestUri!.AbsolutePath == "/stream" ? throw new TaskCanceledException("timeout") : Respond(HttpStatusCode.OK, WebcamList));

        Result<WebcamFeed> result = await webcams.OpenStreamAsync("voron", Ct);

        Assert.Equal("printer.snapshot_failed", result.Error.Code);
        Assert.Contains("in time", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stream_401_HintsAuth()
    {
        MoonrakerWebcams webcams = Webcams(request => request.RequestUri!.AbsolutePath == "/stream" ? Respond(HttpStatusCode.Unauthorized, "") : Respond(HttpStatusCode.OK, WebcamList));

        Result<WebcamFeed> result = await webcams.OpenStreamAsync("voron", Ct);

        Assert.Equal("printer.snapshot_failed", result.Error.Code);
        Assert.Contains("authentication", result.Error.Message, StringComparison.Ordinal);
    }

    private static HttpResponseMessage Respond(HttpStatusCode status, string body, string contentType = "application/json") =>
        new(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, contentType) };

    private static MoonrakerWebcams Webcams(Func<HttpRequestMessage, HttpResponseMessage> handler) =>
        new(
            Options.Create(new PrinterOptions { Printers = [new PrinterConfig { Name = "voron", Url = new Uri("http://voron.lan/"), ApiKey = "k" }] }),
            new SingleClientFactory(new HttpClient(new Stub(handler))));

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}
