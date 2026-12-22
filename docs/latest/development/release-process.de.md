---
icon: fa-solid fa-tag
description: "Wie ein Release von Marshal gebaut und veröffentlicht wird und welche Prüfungen bei jeder Änderung laufen."
---

# Release-Ablauf

Wie ein Release von Marshal gebaut und veröffentlicht wird. Es gibt drei Workflows: `.github/workflows/ci.yaml` prüft jeden Push auf `master` und jeden Pull Request, `.github/workflows/docs.yaml` veröffentlicht die Doku-Website (siehe [Die Doku-Seite](#die-doku-seite)), und `.github/workflows/release.yaml` veröffentlicht ein Release, wenn `release` gepusht wird (siehe [Release durchführen](#release-durchführen)).

## Versionen

- App-Version: `<Version>` in `Directory.Build.props` (in der Systemansicht sichtbar) oder `-p:Version=<x.y.z>` beim Build.
- Home-Assistant-Komponente: wird aus ihrem eigenen Repository [`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha) mit eigener Version veröffentlicht.
- API-Versionen sind getrennt und stehen im Code ([API-Versionierung](api-versioning.md)). Doku-Versionen folgen der API-Version, nicht der App-Version (siehe `CLAUDE.md`).

## Die Doku-Seite

`scripts/build-docs-site.mjs` baut die ganze Seite in einem Lauf (`.github/workflows/docs.yaml` ruft es auf; lokal mit `node scripts/build-docs-site.mjs --out <dir>`, die Seite liegt in `<dir>/public`):

- `/` zeigt die Dokumentation des neuesten Release-Tags (`v*`). Ohne Tag zeigt es den aktuellen Commit.
- `/<major.minor>/` zeigt jede ältere API-Version, die noch unterstützt oder veraltet ist, eingefroren aus dem neuesten Tag, der sie als neueste Version ausgeliefert hat. Das Skript friert sie in temporären Git-Worktrees ein, deshalb wird nie etwas Eingefrorenes eingecheckt oder bleibt im Arbeitsverzeichnis liegen.
- `/next/` zeigt die Dokumentation des aktuellen Commits, mit einem Hinweis auf jeder Seite, dass sie unveröffentlicht ist.

Eine Doku-Änderung auf `master` erscheint also sofort unter `/next/` und unter `/` mit dem nächsten Release. Der Doku-Build läuft nach einem Push auf `master`, der die Doku ändert, und nach jedem Release. Ein fehlgeschlagener `--strict`-Build veröffentlicht nichts.

## Das Image

Das `Dockerfile` im Wurzelverzeichnis baut ein Image, den API-Host plus die SPA:

| Stufe | Macht |
|---|---|
| `build` | Veröffentlicht `src/Marshal.Api` in Release, exportiert das OpenAPI-Dokument (`marshal --export-openapi`), kopiert `web/src/artifacts/highlighting/languages.json` für den Code-Highlighter. |
| `web` | `npm ci` und `npm run build` gegen das exportierte Dokument; eine API-Änderung, die die SPA nicht behandelt, lässt den Image-Build scheitern. |
| `runtime` | `aspnet:10.0` mit `git` und `openssh-client`, läuft als unprivilegierter Benutzer `app` auf Port 8080, verlinkt `marshal` nach `/usr/local/bin`. |

`Marshal.ExecutorHost` hat sein eigenes Image und ist nie Teil dieses Images.

## Prüfungen

Die Prüfungen sind Node-Skripte in `scripts/` ohne Abhängigkeiten, sie laufen also auf dem Laptop genauso wie im CI. Starte sie im Wurzelverzeichnis des Repositorys; `node --test 'scripts/*.test.mjs'` führt ihre Tests aus.

| Prüfung | Befehl | Scheitert, wenn |
|---|---|---|
| Vertrag | `node scripts/check-contract.mjs` | Eine veröffentlichte API-Version seit dem letzten Tag `v*` eine inkompatible Änderung bekommen hat. Das Skript listet jeden Bruch mit seinem JSON-Pfad. Ergänzungen bestehen; eine Version, die seit dem Tag neu ist, besteht; ohne Tag besteht die Prüfung. `--base <ref>` vergleicht mit einem anderen Ref, `--current <dir>` liest die aktuellen Dokumente aus einem anderen Ordner (Standard `web/openapi`). |
| Doku-Version | `node scripts/check-docs-version.mjs` | `version` in `clay.yaml` nicht die neueste API-Version als `major.minor` ist. Es fragt die App mit `marshal --print-api-version`; `--api-version <x.y>` überspringt das. |
| Release-Vorprüfung | `node scripts/release-preflight.mjs` | `<Version>` in `Directory.Build.props` nicht `x.y.z` ist, das Tag `v<version>` lokal oder auf `origin` existiert oder `CHANGELOG.md` keinen nicht leeren Abschnitt `## [<version>]` hat. `--notes <file>` schreibt diesen Abschnitt; `--no-remote` überspringt die Prüfung auf `origin`. |

Eine inkompatible Änderung an einer veröffentlichten API-Version braucht stattdessen eine neue API-Version ([API-Versionierung](api-versioning.md)). Um jede unterstützte Version mit den eingecheckten Dokumenten zu vergleichen, exportier sie mit [`marshal --export-openapi-dir`](../reference/cli.md) und gib den Ordner als `--current` an.

## CI

`ci.yaml` läuft bei Pushes auf `master`, bei Pull Requests gegen `master` oder `release` und kann von anderen Workflows aufgerufen werden. Ein Pull Request in `release` führt nur den Job `release-preflight` aus: die Prüfung [Release-Vorabprüfung](#prüfungen), eine Prüfung, dass der Pull Request von `master` kommt, und ein Warten auf `ci.yaml` auf `master` für denselben Commit, der erfolgreich sein muss. Er baut nichts, weil der Lauf auf `master` diesen Commit schon gebaut und getestet hat. Jeder andere Lauf hat drei Jobs:

| Job | Macht |
|---|---|
| `dotnet` | Baut `Marshal.sln` in Release und führt jedes Projekt unter `tests/*.Tests` aus. Ein scheiterndes Projekt steht in den Annotationen des Laufs; die übrigen Projekte laufen weiter. |
| `web` | Exportiert das OpenAPI-Dokument des Commits, dann `npm ci`, `npm test` und `npm run build` in `web/`. |
| `gates` | Die Prüfungen zu [Vertrag und Doku-Version](#prüfungen), `npx clay-doc@5 check`, `node --test 'scripts/*.test.mjs'`, `shellcheck` für jede versionierte `*.sh` und einen Docker-Build, der nicht gepusht wird. |

Pull Requests brechen ihre eigenen älteren Läufe ab. Die Jobs haben nur Lesezugriff auf das Repository und veröffentlichen nichts.

Auf den gehosteten Runnern dauern die Jobs etwa 3 Minuten (`web`), 9 Minuten (`gates`) und 12 Minuten (`dotnet`, das meiste davon `Marshal.Api.Tests`). Sie laufen parallel, ein Lauf dauert also etwa 12 Minuten.

## Release durchführen

Ein Push auf den Branch `release` veröffentlicht die Version aus `<Version>` in `Directory.Build.props`. Versionen und Changelog ändern Menschen; der Workflow pusht nie einen Commit.

::: steps
1. **Prüfen.** Jede Änderung ist archiviert. Diagramme und Doku passen zum Code. `master` ist grün.
2. **Version.** Setz `<Version>` in `Directory.Build.props` auf das neue `x.y.z`.
3. **Changelog.** Benenn `[Unreleased]` in `CHANGELOG.md` (Keep a Changelog) in `[x.y.z] - <Datum>` um und leg darüber ein neues, leeres `[Unreleased]` an. Nenn Migrationen, neue API-Versionen und Konfigurationsänderungen; die [Anleitung zum Aktualisieren](../installation/upgrading.md) muss sie erwähnen.
4. **Pull Request öffnen.** Auf `master` committen und pushen, dann einen Pull Request von `master` nach `release` öffnen. Seine Prüfung `release-preflight` ist erfolgreich, sobald Version, Tag und Changelog stimmen und CI auf `master` für diesen Commit erfolgreich war. Das Mergen startet das Release, das CI vor dem Veröffentlichen noch einmal auf dem Merge-Commit ausführt.
:::

Der Workflow `.github/workflows/release.yaml` führt danach diese Jobs aus, immer nur ein Release gleichzeitig (`concurrency: release`, nie abgebrochen):

| Job | Macht |
|---|---|
| `preflight` | Führt `scripts/release-preflight.mjs` aus. Bricht ab, wenn `<Version>` nicht `x.y.z` ist, der Tag `v<version>` existiert oder der Changelog keinen Abschnitt `## [<version>]` hat. Gibt Version und Abschnitt weiter. |
| `checks` | Ruft `ci.yaml` auf: jedes .NET-Testprojekt, die Web-Tests und den Build sowie die [Prüfungen](#prüfungen). |
| `publish` | Pusht `ghcr.io/lgruenzweilhtl/marshal` als `<x.y.z>`, `<x.y>` und `latest` (linux/amd64, OCI-Labels, Build-Argumente `VERSION` und `REVISION`). Danach pusht es den Tag `v<version>` und legt das GitHub Release an, mit dem Changelog-Abschnitt als Notizen und den Dateien `install.sh` und `update.sh` (Version eingetragen) sowie `compose.yaml` (`deploy/docker-compose.yml`, auf das Image `<x.y.z>` festgelegt). |
| `docs` | Ruft `docs.yaml` auf, sodass das neue Release unter `/` liegt und die alten API-Versionen eingefroren bleiben. |

Ein fehlgeschlagener Job stoppt alles danach, ein Release ohne grüne Prüfungen veröffentlicht also nichts. Beim ersten Release muss außerdem das GHCR-Paket einmalig von Hand auf öffentlich gestellt werden.

## Prüfen, ob es funktioniert

- Das neue Image startet und `GET /health` antwortet.
- Die Systemansicht zeigt die neue Version.
- Ein bestehendes `/data`-Volume wird beim ersten Start migriert.

## Verwandte Seiten

::: cards
- [Aktualisieren](../installation/upgrading.md)
- [API-Versionierung](api-versioning.md)
:::
