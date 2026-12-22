using System.Globalization;
using System.Text;
using Marshal.Api.Cli.Setup.Services;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// What <c>install.sh</c> needs from a finished setup, as <c>key=value</c> lines (<c>marshal init --result &lt;file&gt;</c>): the
/// ports and links it opens, the Ollama models it pulls, and what is still to do. Never a secret. Written after every successful
/// run, also when a re-run changed nothing, so the start phase can finish what an earlier run left open.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
internal static class InstallResult
{
    public static void Write(string? path, SetupDraft draft, string hostAddress, bool changed, UpgradeOutcome? upgrade = null)
    {
        if (path is null)
            return;

        File.WriteAllText(path, Render(draft, hostAddress, changed, upgrade));
    }

    /// <summary>What <c>marshal init --upgrade</c> did with the layout, for <c>update.sh</c>.</summary>
    /// <param name="Layout"><c>upgraded</c>, <c>current</c> (nothing to do) or <c>edited</c> (the new layout is in <c>compose.yaml.new</c>).</param>
    /// <param name="Https"><c>on</c>, <c>port</c> (the port is taken), <c>edited</c> (not applied because <c>compose.yaml</c> was edited) or <c>no</c> (not part of this install).</param>
    internal sealed record UpgradeOutcome(string Layout, string Https);

    public static string Render(SetupDraft draft, string hostAddress, bool changed, UpgradeOutcome? upgrade = null)
    {
        var text = new StringBuilder();
        void Line(string key, string value) => text.Append(key).Append('=').Append(value.Replace('\n', ' ')).Append('\n');

        Line("changed", changed ? "yes" : "no");
        if (upgrade is not null)
        {
            Line("layout", upgrade.Layout);
            Line("https", upgrade.Https);
        }

        Line("reach", draft.Reach);
        Line("http_port", draft.HttpPort.ToString(CultureInfo.InvariantCulture));
        if (draft.LocalCertificate)
            Line("https_port", draft.HttpsPort.ToString(CultureInfo.InvariantCulture));
        Line("public_url", draft.PublicUrl);

        if (TokenUrl(draft, hostAddress) is { } tokenUrl)
            Line("token_url", tokenUrl);

        foreach (string link in Links(draft))
            Line("link", link);

        foreach (string model in InitCommand.PullModels(draft))
            Line("ollama_model", model);

        if (draft.Demo)
            Line("demo", "yes");
        if (draft.HaUrl.Length > 0)
            Line("home_assistant", "yes");
        Line("config_editor", draft.ConfigEditor ? "yes" : "no");
        foreach (string item in SetupServices.StillToDo(draft))
            Line("todo", item);
        return text.ToString();
    }

    // The plain HTTP address for Home Assistant and other clients with a token; none when the host's address is unknown.
    internal static string? TokenUrl(SetupDraft draft, string hostAddress)
    {
        string address = draft.HostAddress.Length > 0 ? draft.HostAddress : hostAddress;
        return address.Length > 0 ? $"http://{address}:{draft.HttpPort.ToString(CultureInfo.InvariantCulture)}" : null;
    }

    // The addresses a browser can sign in at: always HTTPS.
    internal static IReadOnlyList<string> Links(SetupDraft draft)
    {
        List<string> links = draft.PublicUrl.Length > 0 ? [draft.PublicUrl] : [];
        if (draft.LocalCertificate)
        {
            string local = $"https://localhost:{draft.HttpsPort.ToString(CultureInfo.InvariantCulture)}/";
            if (!links.Contains(local))
                links.Add(local);
        }

        return links;
    }
}
