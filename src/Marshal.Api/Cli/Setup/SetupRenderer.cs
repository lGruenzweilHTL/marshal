using System.Globalization;
using System.Text;
using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Turns the answers into files. <c>config/marshal.yaml</c> starts from the example configuration of the image and is changed
/// through <see cref="IYamlPatcher"/>, so its comments stay; the other example files are copied. Secret values go to one file per
/// secret in <c>secrets/</c>; the configuration refers to them by name only.
/// </summary>
internal sealed class SetupRenderer(IYamlPatcher patcher, string exampleDirectory)
{
    private const UnixFileMode ReadableFile = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode ExecutableFile = ReadableFile | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    private const string Image = "ghcr.io/lgruenzweilhtl/marshal";
    private const string MainFile = "marshal.yaml";
    private const string HaMcpFile = "mcp/ha.yaml";
    private const string ExampleTasksFolder = "tasks/";

    /// <param name="answers">What the wizard learned.</param>
    /// <param name="version">The version of this release; the image in <c>compose.yaml</c> is pinned to it.</param>
    /// <param name="updateScript">The text of <c>update.sh</c>, or null when this build has none.</param>
    public Result<IReadOnlyList<SetupFile>> Render(SetupAnswers answers, string version, string? updateScript)
    {
        string tag = version.Split('+')[0];
        string mainPath = Path.Combine(exampleDirectory, MainFile);
        if (!File.Exists(mainPath))
            return Result.Failure<IReadOnlyList<SetupFile>>(new Error("setup.example_missing", $"The example configuration is missing ({exampleDirectory}).", ErrorType.Failure));

        Result<string> main = patcher.Apply(File.ReadAllText(mainPath), MainOperations(answers));
        if (main.IsFailure)
            return Result.Failure<IReadOnlyList<SetupFile>>(main.Error);

        var files = new List<SetupFile>();
        if (updateScript is not null)
            files.Add(new SetupFile("update.sh", updateScript.Replace("__VERSION__", tag, StringComparison.Ordinal), SetupFileOwner.Operator, ExecutableFile));
        files.Add(new SetupFile("compose.yaml", Compose(answers, tag), SetupFileOwner.Operator, ReadableFile));
        files.Add(new SetupFile($"config/{MainFile}", main.Value, SetupFileOwner.Operator, ReadableFile));

        foreach (string path in Directory.EnumerateFiles(exampleDirectory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(exampleDirectory, path).Replace('\\', '/');
            // tasks/ holds arguments for tasks.create (see the docs): Marshal reads nothing from /config/tasks, so an
            // install does not get them.
            if (relative == MainFile || relative == HaMcpFile || relative.StartsWith(ExampleTasksFolder, StringComparison.Ordinal))
                continue;
            files.Add(new SetupFile($"config/{relative}", File.ReadAllText(path), SetupFileOwner.Operator, ReadableFile));
        }

        if (answers.HaUrl.Length > 0)
        {
            Result<string> mcp = patcher.Apply(File.ReadAllText(Path.Combine(exampleDirectory, HaMcpFile)), [new YamlSetOperation("url", $"{answers.HaUrl.TrimEnd('/')}/api/mcp/assist")]);
            if (mcp.IsFailure)
                return Result.Failure<IReadOnlyList<SetupFile>>(mcp.Error);
            files.Add(new SetupFile($"config/{HaMcpFile}", mcp.Value, SetupFileOwner.Operator, ReadableFile));
        }

        foreach ((string name, string value) in answers.Secrets.OrderBy(secret => secret.Key, StringComparer.Ordinal))
            files.Add(new SetupFile($"secrets/{name}", value, SetupFileOwner.Application, PrivateFile));

        return files;
    }

    private static List<YamlPatchOperation> MainOperations(SetupAnswers a)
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

        if (a.HaUrl.Length > 0)
        {
            operations.Add(new YamlSetOperation("ha.url", a.HaUrl));
            operations.Add(new YamlSetOperation("ha.tokenSecret", SetupWizard.HaToken));
        }

        if (a.PublicDomain.Length > 0)
        {
            operations.Add(new YamlSetOperation("notifications.publicUrl", $"https://{a.PublicDomain}/"));
            if (a.TrustedProxies.Count > 0)
                operations.Add(new YamlSetOperation("http.trustedProxies", a.TrustedProxies.ToList()));
        }

        if (a.LoginProvider == "oidc")
        {
            operations.Add(new YamlSetOperation("auth.providers[0]", new Dictionary<string, object?>
            {
                ["name"] = "oidc",
                ["type"] = "oidc",
                ["displayName"] = "Single sign-on",
                ["authority"] = a.OidcAuthority,
                ["clientId"] = a.OidcClientId,
                ["clientCredentialSecret"] = SetupWizard.OidcClient,
                ["roleMappings"] = new Dictionary<string, object?> { [a.OidcAdminGroup] = "admin" },
            }));
        }
        else if (a.PublicDomain.Length > 0)
        {
            operations.Add(new YamlAddOperation("auth.providers[0]", "serverDomain", a.PublicDomain));
        }

        if (a.Demo)
            operations.Add(new YamlSetOperation("demo.enabled", true));
        if (a.SearxngUrl.Length > 0)
            operations.Add(new YamlSetOperation("web.searxng.url", a.SearxngUrl));

        return operations;
    }

    private static string Compose(SetupAnswers a, string tag)
    {
        bool ollama = new[] { a.ModelEndpoint, a.EmbeddingEndpoint }.Any(IsOllamaService);
        string[] secrets = [.. a.Secrets.Keys.Order(StringComparer.Ordinal)];

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"""
            # Written by `marshal init` for Marshal {tag}. Marshal and its data volume, with the secrets in ./secrets as Docker secrets
            # (files, never part of ./config). Update with ./update.sh; to pin another version change the image tag.
            services:
              marshal:
                image: {Image}:{tag}
                restart: unless-stopped
                ports:
                  - "8080:8080"
                volumes:
                  # ro: the config editor in the web UI is read-only. rw enables it; edit the files from outside with `ro` if you prefer.
                  - ./config:/config:ro
                  - marshal-data:/data

            """);
        if (secrets.Length > 0)
            text.Append("    secrets:\n").AppendJoin("", secrets.Select(name => $"      - {name}\n"));
        if (ollama)
            text.Append("    depends_on:\n      - ollama\n");

        if (ollama)
        {
            text.Append("""

                  ollama:
                    image: ollama/ollama:latest
                    restart: unless-stopped
                    volumes:
                      - ollama-models:/root/.ollama
                    # With an NVIDIA GPU add:
                    # deploy:
                    #   resources:
                    #     reservations:
                    #       devices:
                    #         - driver: nvidia
                    #           count: all
                    #           capabilities: [gpu]

                """);
        }

        if (secrets.Length > 0)
        {
            text.Append("\nsecrets:\n");
            foreach (string name in secrets)
                text.Append(CultureInfo.InvariantCulture, $"  {name}:\n    file: ./secrets/{name}\n");
        }

        text.Append("\nvolumes:\n  marshal-data:\n");
        if (ollama)
            text.Append("  ollama-models:\n");
        return text.ToString();
    }

    // The compose service name `ollama`: the example's default endpoint, which only works with the service next to Marshal.
    private static bool IsOllamaService(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri) && uri.Host == "ollama";
}
