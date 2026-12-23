using Marshal.Abstractions;
using Marshal.Abstractions.Mcp;
using Marshal.Abstractions.Printers;
using Marshal.Abstractions.Rss;
using Marshal.Abstractions.Web;
using Marshal.Core.Mcp;
using Marshal.Integrations.CalDav;
using Marshal.Integrations.GitHub;
using Marshal.Integrations.HomeAssistant;
using Marshal.Integrations.Media;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;

namespace Marshal.Api.Cli.Checks;

/// <summary>
/// Checks of the optional services, each by one cheap read-only call of the client Marshal itself uses. A service that
/// is not configured has no check. Not covered because no such call exists: Jellyfin (Marshal only builds links),
/// mail accounts (set up per user in the web UI), Proxmox (a plugin, reaches the API only inside its sandbox).
/// </summary>
internal sealed class ServiceCheckSource(
    IOptions<HomeAssistantOptions> homeAssistant,
    IHomeAssistantClient haClient,
    IMcpServerCatalog mcpServers,
    IMcpTransportFactory transports,
    IPrinterDirectory printers,
    IPrinterClient printerClient,
    IWebSearchProvider search,
    IRssClient rss,
    IOptions<CalDavOptions> calDav,
    ICalDavClient calDavClient,
    IOptions<MediaOptions> media,
    ISeerrClient seerr,
    IArrClient arr,
    IOptions<GitHubOptions> gitHub,
    IGitHubClient gitHubClient) : IInstanceCheckSource
{
    public IEnumerable<IInstanceCheck> GetChecks()
    {
        if (homeAssistant.Value.Url is not null)
            yield return new ServiceCheck("ha", "Home Assistant", async ct => await haClient.GetTimeZoneAsync(ct));

        foreach (McpServerDefinition server in mcpServers.Servers)
            yield return new McpServerCheck(server, mcpServers, transports);

        foreach (PrinterInfo printer in printers.Printers)
        {
            string name = printer.Name;
            yield return new ServiceCheck($"printer:{name}", $"The printer {name}", async ct => await printerClient.GetQueueAsync(name, ct));
        }

        if (search.IsConfigured)
            yield return new ServiceCheck("searxng", "SearXNG", async ct => await search.SearchAsync("marshal check", "en", 1, ct));
        if (rss.IsConfigured)
            yield return new ServiceCheck("freshrss", "FreshRSS", async ct => await rss.ListCategoriesAsync(ct));

        foreach ((string id, CalDavAccountOptions account) in calDav.Value.Accounts.Where(entry => entry.Value.Url is not null))
        {
            var target = new CalDavAccount(id, account.Url!, account.Username, account.PasswordSecret);
            yield return new ServiceCheck($"caldav:{id}", $"The CalDAV account {id}", async ct => await calDavClient.DiscoverAsync(target, ct));
        }

        MediaOptions options = media.Value;
        if (options.Seerr?.Url is not null)
            yield return new ServiceCheck("seerr", "Seerr", async ct => await seerr.GetRequestsAsync(1, ct));
        foreach (ArrKind kind in new[] { ArrKind.Sonarr, ArrKind.Radarr }.Where(arr.IsConfigured))
            yield return new ServiceCheck(kind.ToString().ToLowerInvariant(), kind.ToString(), async ct => await arr.GetQueueAsync(kind, ct));

        KeyValuePair<string, string> repo = gitHub.Value.Repos.FirstOrDefault(entry => entry.Value.Split('/') is [{ Length: > 0 }, { Length: > 0 }]);
        if (repo.Value is not null)
        {
            string[] parts = repo.Value.Split('/');
            var target = new GitHubRepo(repo.Key, parts[0], parts[1]);
            yield return new ServiceCheck("github", "GitHub", async ct => await gitHubClient.ListPullsAsync(target, "open", 1, ct));
        }
    }
}

/// <summary>Connects to one MCP server the way the tool source does and lists its tools. Servers started as a program (stdio) are not started by the check.</summary>
internal sealed class McpServerCheck(McpServerDefinition server, IMcpServerCatalog catalog, IMcpTransportFactory transports) : IInstanceCheck
{
    public string Id => $"mcp:{server.Id}";

    public async Task<InstanceCheckResult> RunAsync(CancellationToken cancellationToken)
    {
        if (server.Transport == McpTransportKind.Stdio)
            return InstanceCheckResult.Skipped("The server is started as a program on demand; the check does not start it.");

        Result<McpConnectionSettings> settings = await catalog.ResolveAsync(server, cancellationToken);
        if (settings.IsFailure)
            return InstanceCheckResult.Failed($"The settings of the server cannot be resolved ({settings.Error.Code}).", "Check that every secret the server's file names exists.");

        await using McpClient client = await McpClient.CreateAsync(transports.Create(settings.Value), cancellationToken: cancellationToken);
        ModelContextProtocol.Protocol.ListToolsResult page = await client.ListToolsAsync(new ModelContextProtocol.Protocol.ListToolsRequestParams(), cancellationToken);
        return InstanceCheckResult.Ok($"{page.Tools.Count} tools on the first page.");
    }
}
