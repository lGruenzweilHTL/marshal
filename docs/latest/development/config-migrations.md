---
icon: fa-solid fa-right-left
description: "How to write a config migration when a release changes the format of the files in /config."
---

# Config migrations

How to write a config migration when a release changes the format of the files in `/config`. A migration lets `update.sh` change the operator's files for them, so a breaking config change does not need manual steps.

Marshal never rewrites its own `/config`: the volume is mounted read-only and the files are the operator's. Instead the new image runs [`marshal migrate-config`](../reference/cli.md#marshal-migrate-config) in a one-shot container during `update.sh`, before the new version starts.

## When you need one

Write a migration when a release makes a config change that an existing file does not survive:

- a key is renamed or moved,
- a key becomes required, or a value format changes,
- a file moves or is split.

You do not need one for new optional keys with a default, or for keys that only the startup check [rejects with a clear message](../guides/troubleshooting.md) and that a human has to decide on.

## How it works

`ConfigMigrationRunner` (`Marshal.Core/Configuration/Migrations`) takes the version the config was written for (`--from`) and the version of the image (`--to`), and runs every `IConfigMigration` with `from < To <= to`, ordered by `To`.

1. It reads every text file of the config directory into a `ConfigFolder` (in memory).
2. Each migration changes the `ConfigFolder` and returns one line per change.
3. When anything changed, the result is validated with the startup rules (`SetupValidator`, the same check as `marshal init`). A problem returns the key and writes nothing.
4. Only then are the changed files written, one by one and atomically, through `IConfigFileStore`. If a write fails, the files already written are put back.

The runner is idempotent because every migration is: on files that already look as intended it returns no changes, and nothing is written.

## Steps

::: steps
1. **Write the failing test first**

   Put it in `tests/Marshal.Core.Tests/Configuration/Migrations/`. Feed the migration the old text through a `ConfigFolder` and assert the new text, a second run that changes nothing, and that comments and other edits stay. `ConfigMigrationRunnerTests` shows a sample migration and the checks the runner needs.

2. **Implement `IConfigMigration`**

   One class per change, in `src/Marshal.Core/Configuration/Migrations/`:

   ```csharp
   internal sealed class RenameFastModelKey : IConfigMigration
   {
       public Version To => new(0, 4, 0);

       public string Name => "rename-models-fast";

       public Result<IReadOnlyList<string>> Apply(ConfigFolder folder, IYamlPatcher patcher)
       {
           if (folder.Read("marshal.yaml") is not { } text)
               return Result.Success<IReadOnlyList<string>>([]);

           Result<string> patched = patcher.Apply(text, [new YamlRenameKeyOperation("models.fast", "fastModel")]);
           if (patched.IsFailure)
               return patched.Error.Code == YamlPatchErrorCodes.PathNotFound
                   ? Result.Success<IReadOnlyList<string>>([])
                   : Result.Failure<IReadOnlyList<string>>(patched.Error);

           folder.Write("marshal.yaml", patched.Value);
           return Result.Success<IReadOnlyList<string>>(["Renamed models.fast to models.fastModel"]);
       }
   }
   ```

   `To` is the release that needs the change. Use `IYamlPatcher` (`YamlSetOperation`, `YamlRemoveOperation`, `YamlRenameKeyOperation`, `YamlAddOperation`, `YamlAppendOperation`) and never rewrite whole files with a serializer: the patcher keeps comments, key order and quoting. A path that is missing means "already migrated"; it is not an error. Leave secrets alone: `/config` holds only secret names.

3. **List it**

   Add the class to `ConfigMigrations.All` in `ConfigMigrations.cs`. The list is empty until the first release needs a migration.

4. **Document it**

   Add a line to the version's notes in the [upgrading guide](../installation/upgrading.md#notes-for-specific-versions) and to the changelog, saying what `update.sh` changes. Operators who do not use `update.sh` read it as the manual steps.
:::

## Check that it works

```sh
systemd-run --user --scope -q -p MemoryMax=3G -p MemorySwapMax=0 -p CPUQuota=200% nice dotnet test --project tests/Marshal.Core.Tests -- --filter-class Marshal.Core.Tests.Configuration.Migrations.ConfigMigrationRunnerTests
```

Then try it on a copy of a real folder: `marshal migrate-config --from <old> --dir <copy>/config` prints each change, and a second run prints `No config changes needed`.

## Related

::: cards
- [`marshal migrate-config`](../reference/cli.md#marshal-migrate-config)
- [Upgrading](../installation/upgrading.md)
- [Database migrations](database-migrations.md)
:::
