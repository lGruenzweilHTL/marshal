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
    public static void Write(string? path, SetupDraft draft, string hostAddress, bool changed)
    {
        if (path is null)
            return;

        File.WriteAllText(path, Render(draft, hostAddress, changed));
    }

    public static string Render(SetupDraft draft, string hostAddress, bool changed)
    {
        var text = new StringBuilder();
        void Line(string key, string value) => text.Append(key).Append('=').Append(value.Replace('\n', ' ')).Append('\n');

        Line("changed", changed ? "yes" : "no");
        Line("reach", draft.Reach);
        Line("http_port", draft.HttpPort.ToString(CultureInfo.InvariantCulture));
        if (draft.LocalCertificate)
            Line("https_port", draft.HttpsPort.ToString(CultureInfo.InvariantCulture));
        Line("public_url", draft.PublicUrl);

        string address = draft.HostAddress.Length > 0 ? draft.HostAddress : hostAddress;
        if (address.Length > 0)
            Line("token_url", $"http://{address}:{draft.HttpPort.ToString(CultureInfo.InvariantCulture)}");

        List<string> links = draft.PublicUrl.Length > 0 ? [draft.PublicUrl] : [];
        if (draft.LocalCertificate)
        {
            string local = $"https://localhost:{draft.HttpsPort.ToString(CultureInfo.InvariantCulture)}/";
            if (!links.Contains(local))
                links.Add(local);
        }

        foreach (string link in links)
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
}
