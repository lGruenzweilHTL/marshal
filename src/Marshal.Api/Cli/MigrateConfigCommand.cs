using System.Globalization;
using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Configuration.Migrations;

namespace Marshal.Api.Cli;

/// <summary>
/// <c>marshal migrate-config --from &lt;version&gt; --dir &lt;config dir&gt; [--host-uid &lt;uid&gt;]</c>: applies the config changes
/// between the version the config was written for and this release (<paramref name="version"/>), keeping comments, and
/// validates the result like startup does. Run by <c>update.sh</c> in a one-shot container of the target image, as root; the
/// files it writes go back to <c>--host-uid</c>. Exit codes: 0 done (also when nothing was needed), 1 failed (nothing written),
/// 2 usage error.
/// </summary>
internal sealed class MigrateConfigCommand(
    IReadOnlyList<IConfigMigration> migrations,
    IConfigCandidateValidator validator,
    string version,
    Func<string, int, int, bool> chown,
    TextWriter output,
    TextWriter error)
{
    private const string Usage = """
        Usage: marshal migrate-config --from <version> --dir <config dir> [--host-uid <uid>]
          Applies the config changes needed between <version> and this release to the files in <config dir>.
        """;

    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        string? from = null;
        string? directory = null;
        int? hostUid = null;
        for (int i = 0; i < args.Count; i += 2)
        {
            if (i + 1 >= args.Count)
                return await UsageAsync($"{args[i]} needs a value.");
            string value = args[i + 1];
            switch (args[i])
            {
                case "--from":
                    from = value;
                    break;
                case "--dir":
                    directory = value;
                    break;
                case "--host-uid":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int uid))
                        return await UsageAsync("--host-uid needs a user id.");
                    hostUid = uid;
                    break;
                default:
                    return await UsageAsync($"Unknown option {args[i]}.");
            }
        }

        if (from is null || directory is null)
            return await UsageAsync("--from and --dir are required.");
        if (ParseVersion(from) is not { } fromVersion)
            return await UsageAsync($"'{from}' is not a version.");
        if (ParseVersion(version) is not { } toVersion)
        {
            await error.WriteLineAsync($"This build has no usable version ('{version}').");
            return 1;
        }

        if (!Directory.Exists(directory))
        {
            await error.WriteLineAsync($"The config directory {directory} does not exist.");
            return 1;
        }

        var runner = new ConfigMigrationRunner(
            new FileConfigFileStore(directory, [new MigrationConfigFileKind()]), new YamlTextPatcher(), validator, migrations);
        Result<ConfigMigrationReport> result = await runner.RunAsync(fromVersion, toVersion, ct);
        if (result.IsFailure)
        {
            await error.WriteLineAsync(result.Error.Message);
            return 1;
        }

        if (result.Value.Changes.Count == 0 && result.Value.WrittenFiles.Count == 0)
        {
            await output.WriteLineAsync($"No config changes needed between {from} and {version.Split('+')[0]}.");
            return 0;
        }

        foreach (string change in result.Value.Changes)
            await output.WriteLineAsync(change);
        foreach (string file in result.Value.WrittenFiles)
        {
            string path = Path.Combine(directory, file);
            // Only the owner: the group stays, so a config folder shared with Marshal's group keeps working for the config editor.
            if (hostUid is { } uid && !chown(path, uid, Setup.SystemOwnership.KeepGroup))
                await output.WriteLineAsync($"Could not set the owner of {file}; run: sudo chown {uid} {path}");
        }

        await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"Migrated {result.Value.WrittenFiles.Count} config files."));
        return 0;
    }

    /// <summary>The numbers of <c>1.2.3</c>, <c>v1.2.3</c> or <c>1.2.3-rc.1+build</c>.</summary>
    internal static Version? ParseVersion(string text)
    {
        string trimmed = text.TrimStart('v');
        int cut = trimmed.IndexOfAny(['-', '+']);
        string numbers = cut < 0 ? trimmed : trimmed[..cut];
        return numbers.Count(c => c == '.') == 2 && Version.TryParse(numbers, out Version? parsed) ? parsed : null;
    }

    private async Task<int> UsageAsync(string problem)
    {
        await error.WriteLineAsync(problem);
        await error.WriteLineAsync(Usage);
        return 2;
    }
}
