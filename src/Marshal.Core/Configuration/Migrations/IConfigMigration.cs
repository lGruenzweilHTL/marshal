using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Configuration.Migrations;

/// <summary>
/// One change to the files of <c>/config</c> that a release needs (a renamed or moved key, a new required key). Runs in
/// <c>marshal migrate-config</c> of the target image while the operator updates; Marshal never rewrites its own config at startup.
/// </summary>
public interface IConfigMigration
{
    /// <summary>The release that needs the change. It applies to installs older than this and not newer than the target.</summary>
    Version To { get; }

    /// <summary>A short name for messages and logs.</summary>
    string Name { get; }

    /// <summary>
    /// Changes <paramref name="folder"/> in memory. Must be idempotent: on files that already look as intended it changes
    /// nothing and returns an empty list. Returns one line per change for the operator.
    /// </summary>
    Result<IReadOnlyList<string>> Apply(ConfigFolder folder, IYamlPatcher patcher);
}
