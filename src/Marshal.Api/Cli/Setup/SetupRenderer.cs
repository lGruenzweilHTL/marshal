using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup.Services;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Turns the answers into files. <c>config/marshal.yaml</c> starts from the example configuration of the image and is changed
/// through <see cref="IYamlPatcher"/>, so its comments stay; the other example files are copied. Secret values go to one file per
/// secret in <c>secrets/</c>; the configuration refers to them by name only.
/// </summary>
internal sealed class SetupRenderer(IYamlPatcher patcher, string exampleDirectory, string templatesDirectory = "")
{
    private const UnixFileMode ReadableFile = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode ExecutableFile = ReadableFile | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    private const string MainFile = "marshal.yaml";
    private const string HaMcpFile = "mcp/ha.yaml";
    private const string ExampleTasksFolder = "tasks/";

    /// <param name="answers">What the wizard learned.</param>
    /// <param name="version">The version of this release; the image in <c>compose.yaml</c> is pinned to it.</param>
    /// <param name="updateScript">The text of <c>update.sh</c>, or null when this build has none.</param>
    public Result<IReadOnlyList<SetupFile>> Render(SetupDraft answers, string version, string? updateScript)
    {
        string tag = version.Split('+')[0];
        string mainPath = Path.Combine(exampleDirectory, MainFile);
        if (!File.Exists(mainPath))
            return Result.Failure<IReadOnlyList<SetupFile>>(new Error("setup.example_missing", $"The example configuration is missing ({exampleDirectory}).", ErrorType.Failure));

        Result<string> main = patcher.Apply(File.ReadAllText(mainPath), MainOperations(answers));
        if (main.IsFailure)
            return Result.Failure<IReadOnlyList<SetupFile>>(main.Error);

        // With the config editor Marshal's group may write the files; without it nothing changes for the operator.
        (SetupFileOwner configOwner, UnixFileMode configMode) = ConfigOwnership(answers);
        var files = new List<SetupFile>();
        if (updateScript is not null)
            files.Add(new SetupFile("update.sh", updateScript.Replace("__VERSION__", tag, StringComparison.Ordinal), SetupFileOwner.Operator, ExecutableFile));
        files.Add(new SetupFile("compose.yaml", ComposeRenderer.Compose(answers, tag), SetupFileOwner.Operator, ReadableFile));
        if (answers.CaddyDomain.Length > 0)
            files.Add(new SetupFile(ComposeRenderer.CaddyfilePath, ComposeRenderer.Caddyfile(answers), SetupFileOwner.Operator, ReadableFile));
        files.Add(new SetupFile($"config/{MainFile}", main.Value, configOwner, configMode));

        foreach (string path in Directory.EnumerateFiles(exampleDirectory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(exampleDirectory, path).Replace('\\', '/');
            // tasks/ holds arguments for tasks.create (see the docs): Marshal reads nothing from /config/tasks, so an
            // install does not get them.
            if (relative == MainFile || relative == HaMcpFile || relative.StartsWith(ExampleTasksFolder, StringComparison.Ordinal))
                continue;
            files.Add(new SetupFile($"config/{relative}", File.ReadAllText(path), configOwner, configMode));
        }

        if (answers.HaUrl.Length > 0)
        {
            Result<string> mcp = patcher.Apply(File.ReadAllText(Path.Combine(exampleDirectory, HaMcpFile)), [new YamlSetOperation("url", $"{answers.HaUrl.TrimEnd('/')}/api/mcp/assist")]);
            if (mcp.IsFailure)
                return Result.Failure<IReadOnlyList<SetupFile>>(mcp.Error);
            files.Add(new SetupFile($"config/{HaMcpFile}", mcp.Value, configOwner, configMode));
        }

        foreach (ISetupService service in SetupServices.Selected(answers).Where(service => !service.Later))
        {
            foreach (ServiceFile file in service.Files(answers, templatesDirectory))
                files.Add(new SetupFile($"config/{file.Path}", file.Content, configOwner, configMode));
        }

        foreach ((string name, string value) in answers.Secrets.OrderBy(secret => secret.Key, StringComparer.Ordinal))
            files.Add(new SetupFile($"secrets/{name}", value, SetupFileOwner.Application, PrivateFile));

        return files;
    }

    // The embedding server shares the key of the chat server, or has its own.
    private static string? EmbeddingKeyName(SetupDraft a)
    {
        if (a.EmbeddingProvider != "openai-compatible")
            return null;
        if (a.EmbeddingUsesChatKey && a.Secrets.ContainsKey(SetupWizard.OpenAiKey))
            return SetupWizard.OpenAiKey;
        return a.Secrets.ContainsKey(SetupWizard.EmbeddingKey) ? SetupWizard.EmbeddingKey : null;
    }

    // The one an install already has, else Home Assistant's, else the host's; one that this system does not know is left out (the instance then uses UTC).
    private static string? TimeZone(SetupDraft a)
    {
        string zone = a.InstalledTimeZone.Length > 0 ? a.InstalledTimeZone : a.HaTimeZone.Length > 0 ? a.HaTimeZone : a.HostTimeZone;
        return zone.Length > 0 && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _) ? zone : null;
    }

    /// <summary>Every change to <c>marshal.yaml</c> the answers stand for, in the order they are applied.</summary>
    public static List<YamlPatchOperation> ConfigOperations(SetupDraft a) => MainOperations(a);

    /// <summary>Who owns the files of <c>config/</c> and with what mode: Marshal's group may write them with the config editor.</summary>
    public static (SetupFileOwner Owner, UnixFileMode Mode) ConfigOwnership(SetupDraft a) =>
        a.ConfigEditor ? (SetupFileOwner.Shared, ReadableFile | UnixFileMode.GroupWrite) : (SetupFileOwner.Operator, ReadableFile);

    private static List<YamlPatchOperation> MainOperations(SetupDraft a)
    {
        List<YamlPatchOperation> operations = [new YamlSetOperation("owner.language", a.Language)];

        string? keyName = a.Provider switch
        {
            "anthropic" => SetupWizard.AnthropicKey,
            "openai-compatible" when a.Secrets.ContainsKey(SetupWizard.OpenAiKey) => SetupWizard.OpenAiKey,
            _ => null,
        };
        foreach ((string tier, string model) in new[] { ("fast", a.FastModel), ("standard", a.StandardModel) })
        {
            string path = $"models.{tier}";
            operations.Add(new YamlSetOperation($"{path}.provider", a.Provider));
            operations.Add(new YamlSetOperation($"{path}.model", model));
            if (a.Provider == "anthropic")
            {
                operations.Add(new YamlRemoveOperation($"{path}.endpoint"));
                operations.Add(new YamlSetOperation($"{path}.contextLength", 200000));
                if (KnownModels.ClaudePrice(model) is var (input, output, cached))
                {
                    operations.Add(new YamlSetOperation($"{path}.vision", true));
                    operations.Add(new YamlSetOperation($"{path}.price", new Dictionary<string, object?>
                    {
                        ["inputPerMTok"] = input,
                        ["outputPerMTok"] = output,
                        ["cachedPerMTok"] = cached,
                    }));
                }
            }
            else
            {
                operations.Add(new YamlSetOperation($"{path}.endpoint", a.ModelEndpoint));
            }

            if (keyName is not null)
                operations.Add(new YamlAddOperation(path, "apiKeySecret", keyName));
        }

        operations.Add(new YamlSetOperation("embedding.provider", a.EmbeddingProvider));
        operations.Add(new YamlSetOperation("embedding.model", a.EmbeddingModel));
        operations.Add(new YamlSetOperation("embedding.endpoint", a.EmbeddingEndpoint));
        if (EmbeddingKeyName(a) is { } embeddingKey)
            operations.Add(new YamlAddOperation("embedding", "apiKeySecret", embeddingKey));

        if (a.HaUrl.Length > 0)
        {
            operations.Add(new YamlSetOperation("ha.url", a.HaUrl));
            operations.Add(new YamlSetOperation("ha.tokenSecret", SetupWizard.HaToken));
        }

        if (TimeZone(a) is { } timeZone)
            operations.Add(new YamlSetOperation("instance.timeZone", timeZone));
        if (a.PublicUrl.Length > 0)
            operations.Add(new YamlSetOperation("notifications.publicUrl", a.PublicUrl));
        if (a.PathBase.Length > 0)
            operations.Add(new YamlSetOperation("http.pathBase", a.PathBase));
        if (a.LocalCertificate)
        {
            operations.Add(new YamlSetOperation("http.localCertificate", new Dictionary<string, object?>
            {
                ["enabled"] = true,
                ["names"] = a.LocalNames.ToList(),
                ["port"] = ComposeRenderer.ContainerHttpsPort,
            }));
        }

        if (a.TrustedProxies.Count > 0)
            operations.Add(new YamlSetOperation("http.trustedProxies", a.TrustedProxies.ToList()));

        if (a.ServerDomain.Length > 0)
            operations.Add(new YamlAddOperation("auth.providers[0]", "serverDomain", a.ServerDomain));

        if (a.Demo)
            operations.Add(new YamlSetOperation("demo.enabled", true));
        foreach (ISetupService service in SetupServices.Selected(a).Where(service => !service.Later))
            operations.AddRange(service.Operations(a));

        return operations;
    }
}
