using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asp.Versioning;
using Marshal.Api.Hosting;
using Marshal.Api.Versioning;

namespace Marshal.Api.Cli;

/// <summary>
/// <c>--export-openapi &lt;file&gt;</c> writes the v1 OpenAPI document without starting the server (the document endpoint
/// is invoked in-process), so the SPA build can generate its API types without a running instance.
/// <c>--export-openapi-dir &lt;dir&gt;</c> writes one <c>v&lt;major&gt;.json</c> per supported version, and
/// <c>--print-api-version</c> prints the newest one as <c>major.minor</c> (both for the CI gates).
/// </summary>
internal static class OpenApiExport
{
    private const string FileFlag = "--export-openapi";
    private const string DirectoryFlag = "--export-openapi-dir";
    private const string VersionFlag = "--print-api-version";

    private static readonly JsonSerializerOptions _indented = new() { WriteIndented = true };

    public static bool IsRequested(string[] args) => args is [FileFlag or DirectoryFlag or VersionFlag, ..];

    public static async Task<int> RunAsync(string[] args, IDictionary environment, TextWriter? error = null, TextWriter? output = null)
    {
        if (args is [VersionFlag])
        {
            ApiVersion newest = ApiVersions.Supported.Max()!;
            await (output ?? Console.Out).WriteLineAsync($"{newest.MajorVersion}.{newest.MinorVersion}");
            return 0;
        }

        if (args is [DirectoryFlag, { } directory])
        {
            Directory.CreateDirectory(directory);
            await using WebApplication app = CreateApp(environment);
            foreach (ApiVersion version in ApiVersions.Supported.Concat(ApiVersions.Deprecated).DistinctBy(v => v.MajorVersion))
            {
                string name = ApiVersions.DocumentName(version);
                await WriteDocumentAsync(app, name, Path.Combine(directory, $"{name}.json"));
            }

            return 0;
        }

        if (args is not [FileFlag, { } path])
        {
            await (error ?? Console.Error).WriteLineAsync($"Usage: marshal {FileFlag} <file> | {DirectoryFlag} <dir> | {VersionFlag}");
            return 2;
        }

        await using WebApplication single = CreateApp(environment);
        await WriteDocumentAsync(single, ApiVersions.DocumentName(ApiVersions.V1), path);
        return 0;
    }

    private static WebApplication CreateApp(IDictionary environment)
    {
        WebApplication app = MarshalApp.Create([], environment);
        // Normally done when the server starts: registers the mapped endpoints with routing, which is where the
        // (versioned) API explorer finds them.
        app.UseEndpoints(_ => { });
        return app;
    }

    private static async Task WriteDocumentAsync(WebApplication app, string documentName, string path)
    {
        RouteEndpoint endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(candidate => candidate.RoutePattern.RawText?.StartsWith("/openapi/", StringComparison.Ordinal) == true);

        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        using var body = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = HttpMethods.Get;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = $"/openapi/{documentName}.json";
        context.Request.RouteValues["documentName"] = documentName;
        context.Response.Body = body;
        await endpoint.RequestDelegate!(context);

        // The server list reflects the request host; the SPA calls the API same-origin, so it is left out.
        JsonObject document = JsonNode.Parse(body.ToArray())!.AsObject();
        document.Remove("servers");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, document.ToJsonString(_indented) + "\n");
    }
}
