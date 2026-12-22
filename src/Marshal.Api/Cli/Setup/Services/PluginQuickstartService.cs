namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// The example plugin (current weather from Open-Meteo) and <c>marshal.d.ts</c>, copied from the template embedded in the image into
/// <c>config/plugins/</c>. The plugin shows as pending until an admin reads and approves it, so nothing runs without that
/// decision. It is a starting point to edit, which is why the config editor matters for it.
/// </summary>
internal sealed class PluginQuickstartService : ISetupService
{
    public const string TemplateFolder = "example";

    public string Id => "plugin";

    public string Name => "Plugin quickstart (example weather plugin)";

    public string DocsUrl => Docs.Page("guides/integrations/plugins");

    // Plugins live in config/plugins/, no key of marshal.yaml.
    public IReadOnlyList<string> ConfigKeys => [];

    public bool Later => false;

    public IReadOnlyList<ServiceQuestion> Questions => [];

    public IReadOnlyList<Marshal.Core.Configuration.Editing.YamlPatchOperation> Operations(SetupDraft draft) => [];

    public IReadOnlyList<ServiceFile> Files(SetupDraft draft, string templates)
    {
        string source = Path.Combine(templates, TemplateFolder);
        var files = new List<ServiceFile>();
        if (Directory.Exists(source))
        {
            foreach (string path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                files.Add(new ServiceFile($"plugins/{TemplateFolder}/{Path.GetRelativePath(source, path).Replace('\\', '/')}", File.ReadAllText(path)));
        }

        string types = Path.Combine(templates, "marshal.d.ts");
        if (File.Exists(types))
            files.Add(new ServiceFile("plugins/marshal.d.ts", File.ReadAllText(types)));
        return files;
    }

    public bool Read(ConfigDocument config, string root, SetupDraft draft) =>
        File.Exists(Path.Combine(root, "config", "plugins", TemplateFolder, "plugin.yaml"));

    public string Summary(SetupDraft draft) => "plugins/example";

    public IEnumerable<string> StillToDo(SetupDraft draft) =>
    [
        "Plugin quickstart: open System > Configuration, choose the plugin \"example\", read what it may do and Approve it. Until then it stays pending. Edit it in the config editor or in config/plugins/example/ (the docs show how to write your own).",
    ];
}
