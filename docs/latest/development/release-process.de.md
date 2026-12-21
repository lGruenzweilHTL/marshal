---
icon: fa-solid fa-tag
description: "Wie ein Release von Marshal gebaut und veröffentlicht wird und welche Prüfungen bei jeder Änderung laufen."
---

# Release-Ablauf

Wie ein Release von Marshal gebaut und veröffentlicht wird. Es gibt zwei Workflows: `.github/workflows/docs.yaml` veröffentlicht die Doku-Website, und `.github/workflows/ci.yaml` prüft jeden Push auf `master` und jeden Pull Request. Images veröffentlicht noch nichts; Releases werden von Hand getaggt.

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

`ci.yaml` läuft bei Pushes auf `master`, bei Pull Requests dagegen und kann von anderen Workflows aufgerufen werden. Er hat drei Jobs:

| Job | Macht |
|---|---|
| `dotnet` | Baut `Marshal.sln` in Release und führt jedes Projekt unter `tests/*.Tests` aus. Ein scheiterndes Projekt steht in den Annotationen des Laufs; die übrigen Projekte laufen weiter. |
| `web` | Exportiert das OpenAPI-Dokument des Commits, dann `npm ci`, `npm test` und `npm run build` in `web/`. |
| `gates` | Die Prüfungen zu [Vertrag und Doku-Version](#prüfungen), `npx clay-doc@5 check`, `node --test 'scripts/*.test.mjs'`, `shellcheck` für jede versionierte `*.sh` und einen Docker-Build, der nicht gepusht wird. |

Pull Requests brechen ihre eigenen älteren Läufe ab. Die Jobs haben nur Lesezugriff auf das Repository und veröffentlichen nichts.

## Checkliste für ein Release

::: steps
1. **Prüfen.** Jede Änderung ist archiviert. Alle .NET-Testprojekte, `npm test` und `npm run build` laufen durch. Diagramme und Doku passen zum Code.
2. **Version.** Setz die App-Version.
3. **Changelog.** Verschieb die Einträge unter `[Unreleased]` in `CHANGELOG.md` (Keep a Changelog) unter die neue Version. Nenn Migrationen, neue API-Versionen und Konfigurationsänderungen; die [Anleitung zum Aktualisieren](../installation/upgrading.md) muss sie erwähnen.
4. **Bauen und taggen.** `docker build -t marshal:<version> .`, `git tag v<version>`, beides pushen.
:::

## Prüfen, ob es funktioniert

- Das neue Image startet und `GET /health` antwortet.
- Die Systemansicht zeigt die neue Version.
- Ein bestehendes `/data`-Volume wird beim ersten Start migriert.

## Verwandte Seiten

::: cards
- [Aktualisieren](../installation/upgrading.md)
- [API-Versionierung](api-versioning.md)
:::
