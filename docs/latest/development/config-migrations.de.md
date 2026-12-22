---
icon: fa-solid fa-right-left
description: "Wie du eine Konfigurationsmigration schreibst, wenn ein Release das Format der Dateien in /config ändert."
---

# Konfigurationsmigrationen

Wie du eine Konfigurationsmigration schreibst, wenn ein Release das Format der Dateien in `/config` ändert. Eine Migration lässt `update.sh` die Dateien des Betreibers für ihn ändern, sodass eine inkompatible Konfigurationsänderung keine manuellen Schritte braucht.

Marshal schreibt seine eigene `/config` nie um: Das Volume ist schreibgeschützt eingehängt, und die Dateien gehören dem Betreiber. Stattdessen führt das neue Image während `update.sh` in einem Einmal-Container [`marshal migrate-config`](../reference/cli.md#marshal-migrate-config) aus, bevor die neue Version startet.

## Wann du eine brauchst

Schreibe eine Migration, wenn ein Release eine Konfigurationsänderung enthält, die eine vorhandene Datei nicht übersteht:

- ein Schlüssel wird umbenannt oder verschoben,
- ein Schlüssel wird Pflicht, oder ein Wertformat ändert sich,
- eine Datei wird verschoben oder geteilt.

Keine brauchst du für neue optionale Schlüssel mit Standardwert oder für Schlüssel, die nur die Startprüfung [mit einer klaren Meldung ablehnt](../guides/troubleshooting.md) und über die ein Mensch entscheiden muss.

## Wie es funktioniert

`ConfigMigrationRunner` (`Marshal.Core/Configuration/Migrations`) nimmt die Version, für die die Konfiguration geschrieben wurde (`--from`), und die Version des Images (`--to`) und führt jede `IConfigMigration` mit `from < To <= to` aus, geordnet nach `To`.

1. Er liest jede Textdatei des Konfigurationsordners in einen `ConfigFolder` (im Speicher).
2. Jede Migration ändert den `ConfigFolder` und gibt pro Änderung eine Zeile zurück.
3. Hat sich etwas geändert, prüft der Runner das Ergebnis mit den Startregeln (`SetupValidator`, dieselbe Prüfung wie `marshal init`). Ein Problem gibt den Schlüssel zurück und schreibt nichts.
4. Erst dann werden die geänderten Dateien einzeln und atomar über `IConfigFileStore` geschrieben. Schlägt ein Schreiben fehl, werden die schon geschriebenen Dateien zurückgesetzt.

Der Runner ist idempotent, weil jede Migration es ist: Auf Dateien, die schon wie gewünscht aussehen, gibt sie keine Änderungen zurück, und es wird nichts geschrieben.

## Schritte

::: steps
1. **Schreibe zuerst den fehlschlagenden Test**

   Lege ihn in `tests/Marshal.Core.Tests/Configuration/Migrations/` ab. Gib der Migration den alten Text über einen `ConfigFolder` und prüfe den neuen Text, einen zweiten Lauf ohne Änderung und dass Kommentare und andere Änderungen erhalten bleiben. `ConfigMigrationRunnerTests` zeigt eine Beispielmigration und die Prüfungen, die der Runner braucht.

2. **Implementiere `IConfigMigration`**

   Eine Klasse pro Änderung, in `src/Marshal.Core/Configuration/Migrations/`:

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

   `To` ist das Release, das die Änderung braucht. Nimm `IYamlPatcher` (`YamlSetOperation`, `YamlRemoveOperation`, `YamlRenameKeyOperation`, `YamlAddOperation`, `YamlAppendOperation`) und schreibe nie ganze Dateien mit einem Serializer um: Der Patcher behält Kommentare, Schlüsselreihenfolge und Anführungszeichen. Ein fehlender Pfad heißt „schon migriert“, kein Fehler. Lass Secrets in Ruhe: `/config` enthält nur Secret-Namen.

3. **Trage sie ein**

   Füge die Klasse zu `ConfigMigrations.All` in `ConfigMigrations.cs` hinzu. Die Liste ist leer, bis das erste Release eine Migration braucht.

4. **Dokumentiere sie**

   Ergänze die Hinweise zur Version im [Upgrade-Leitfaden](../installation/upgrading.md#hinweise-zu-bestimmten-versionen) und im Changelog um eine Zeile, was `update.sh` ändert. Betreiber ohne `update.sh` lesen sie als manuelle Schritte.
:::

## Prüfen, ob es funktioniert

```sh
systemd-run --user --scope -q -p MemoryMax=3G -p MemorySwapMax=0 -p CPUQuota=200% nice dotnet test --project tests/Marshal.Core.Tests -- --filter-class Marshal.Core.Tests.Configuration.Migrations.ConfigMigrationRunnerTests
```

Probiere es danach an einer Kopie eines echten Ordners aus: `marshal migrate-config --from <alt> --dir <Kopie>/config` gibt jede Änderung aus, und ein zweiter Lauf gibt `No config changes needed` aus.

## Verwandte Seiten

::: cards
- [`marshal migrate-config`](../reference/cli.md#marshal-migrate-config)
- [Upgrade](../installation/upgrading.md)
- [Datenbankmigrationen](database-migrations.md)
:::
