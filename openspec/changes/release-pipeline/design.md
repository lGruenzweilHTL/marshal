# Design

## Context

- The only workflow is `.github/workflows/docs.yaml`: Clay 5 builds `docs/` on pushes to master and deploys it to GitHub Pages (Pages source: workflow). The repository is public, so the hosted runners and GHCR storage cost nothing.
- The root `Dockerfile` builds one image in three stages: publish plus OpenAPI export, SPA build, and runtime on `aspnet:10.0` as user `app`. The app version comes from `<Version>` in `Directory.Build.props`, which `-p:Version=` can override.
- `v0.1.0` was tagged by hand. The docs still sit directly in `docs/`; Clay versions need `docs/latest/` (`clay version` moves them once).
- Clay 5 has no "unreleased" or "next" flag. The latest version always sits at the site root, and older versions are folders `docs/<name>/` copied by `clay version`. `clay build` takes `CLAY_BASE_URL` and `--out`.
- `MarshalCli` already dispatches `tokens`, `demo` and `plugins` before the web host starts. `ConfigurationStage.Check(IServiceProvider, IDictionary)` collects every startup config error without the database or resolved secrets. `IYamlPatcher` (`YamlTextPatcher`) changes YAML while keeping comments.
- The full API test suite takes about 15 minutes on two capped cores. Hosted runners have 4 cores and 16 GB.

## Goals / Non-Goals

**Goals:**
- The gates in `specs/release-pipeline` run the same way on a laptop as in CI: every gate is a script under `scripts/` that the workflows call.
- One Pages deployment holds both the released docs and the docs under `/next/`.
- `marshal init` is plain .NET code behind a small prompt interface, so it is tested with xUnit like the other commands.

**Non-Goals:**
- No reusable workflow or composite actions. Two repositories don't justify the indirection.
- No caching beyond the actions' built-in NuGet, npm and buildx layer caches.

## Decisions

### D1. Three workflows, gates as scripts

- `ci.yaml` runs on pushes to master, on pull requests and on `workflow_call`. It has three jobs: `dotnet` (build, every test project, coverage left out), `web` (`npm ci`, `npm test`, `npm run build` against the freshly exported OpenAPI document), and `gates` (contract, docs version, `clay check`, `docker build` with `push: false`).
- `release.yaml` runs on pushes to `release`. Jobs: `preflight` (version, tag and changelog checks), `checks` (calls `ci.yaml`), `publish` (buildx push, tag, GitHub Release), then `docs` (calls `docs.yaml`). `concurrency: release`, never cancelled.
- `docs.yaml` runs on pushes to master that change docs inputs, on `workflow_call` and on `workflow_dispatch`.
- Gate scripts are Node (`.mjs`, no dependencies, like `scripts/docs-openapi.mjs`): `release-preflight.mjs`, `check-contract.mjs`, `check-docs-version.mjs` and `build-docs-site.mjs`. *Alternative:* inline bash in YAML. Rejected because it can't be run or tested locally.

### D2. Version source and preflight

`release-preflight.mjs` reads `<Version>` with a regex (a single line in `Directory.Build.props`) and requires SemVer `x.y.z`. It checks `git ls-remote --tags origin v<version>` and the `## [<version>]` heading, and prints `version`, `minor` (`x.y`) and the changelog section as step outputs. The release uses `git tag` plus `gh api` (REST `POST /repos/.../releases`) with `GITHUB_TOKEN`. Permissions: `contents: write`, `packages: write`. *Alternative:* `release-please` or `semantic-release`. Rejected: they push commits and own the changelog, and the user chose human-edited versions.

### D3. Contract gate

CI already gets the export: `marshal --export-openapi` runs in the Docker build stage and in the `web` job. `check-contract.mjs` finds the latest `v*` tag (`git describe --tags --abbrev=0 --match 'v*'`, so the workflows check out with `fetch-depth: 0`). It reads `web/openapi/v<major>.json` at that tag and the fresh export of each version, and reports breaking changes only (the user chose "block breaking, allow additions"). The rules, resolved through `$ref`s:
- **Operations:** removing a path or method, or a documented success status, is breaking.
- **Request side** (parameters, request bodies, schemas reachable from them): a new required parameter or property, a property that becomes required, a removed accepted enum value, a narrower type, or a removed media type is breaking.
- **Response side:** a removed property, a property that leaves `required`, a changed or widened type (for example, newly nullable), or a removed media type is breaking.
- **Not breaking:** new operations, statuses, optional request fields, response fields, schemas, enum values in responses, and changes to `description`, `example` or `summary`.

The rules are a small hand-written walker with table tests in `scripts/check-contract.test.mjs` (`node --test`). One of those tests runs `v0.1.0` against the current document, which must pass. *Alternative:* `oasdiff` (a Go binary with a breaking-change mode). Considered, but it adds a third-party binary download to CI. Revisit if the walker grows past roughly 200 lines. An optional `--base <ref>` lets developers compare against another ref.

**Rule change:** CLAUDE.md's "Never change a published version's contract in place" becomes "Never make a breaking change to a published version; additions are allowed." The API versioning docs page changes the same way.

To export every supported version, `--export-openapi` gains a directory form (`--export-openapi-dir <dir>`, one `v<major>.json` per document name). It also prints the newest version as `major.minor` with `--print-api-version` for the docs-version gate. Both stay in `OpenApiExport`. *Alternative:* parse `ApiVersions.cs` with a regex. Rejected because it is brittle; the exported documents are the contract.

### D4. Docs-version gate

`check-docs-version.mjs` compares `version` in `clay.yaml` with `marshal --print-api-version`. CI runs it in the `gates` job after the export. The CLAUDE.md procedure shrinks to: when you add an API version, set `clay.yaml` `version` to it in the same change; CI handles the rest.

### D5. Building the docs site (released, frozen and `/next/`)

`build-docs-site.mjs`, run by `docs.yaml`:

1. **Released part.** Release ref R = latest `v*` tag (or master if there is none). `git worktree add` R into a temp folder.
2. **Older versions.** For each API version other than the newest of R's supported and deprecated set, it picks the latest tag T whose newest version was that one. It reads `clay.yaml` `version` at T; for older tags without that key, it falls back to `ApiVersions.cs` at T, used only for history. It adds T as another worktree and runs `npx clay-doc@5 version <name> --yes` there. That moves `docs/` into `docs/latest/` for old layouts, then copies, filling in variables and includes as of T. It then copies `docs/<name>/` into R's worktree. Results are cached per tag in the Actions cache.
3. It builds R with `npx clay-doc@5 build --strict --out <site>`.
4. **Next.** It builds the current commit (`--next-ref`, default `HEAD`) with `CLAY_BASE_URL=<base>next/` and `--out <tmp>`, then copies `<tmp>/public` to `<site>/public/next/`. The banner exists only in this build. `clay.yaml` keeps its `head` tags in `head.yaml` (a documented split file). For this build the script rewrites that file in its temporary worktree: it moves the asset link under `<base>next/` and adds a `script` entry with inline `code`. The script puts a `role="status"` bar at the bottom of the page (a fixed bar outside the app root, in German on `/de/` pages) with the text "Unreleased: these docs describe master" and a link to the same path under the released base.

**Task 4.1 result (Clay 5.1.0, read in source and checked with real builds):**
- `head.script`, `head.link` and `head.meta` entries are passed to the page head unchanged (`app/layouts/default.vue`, `useHead`). A `script` entry with `code` becomes an inline `<script>` in every page's HTML. `CLAY_BASE_URL` rewrites Clay's own asset URLs (`/marshal/next/_nuxt/...`, favicon, canonical) but **not** `head` hrefs: `href: "/marshal/assets/marshal.css"` stays as written. A base-relative URL does not work either, because pages sit at different depths. So the script rewrites the prefix for the `/next/` build, as above.
- The inline script runs once, when the page loads. A client-side navigation keeps the same head entry and does not run it again. The banner therefore sits outside `#__nuxt` (so Vue never removes it), is created once, and refreshes its link target when the pointer or keyboard reaches the link. Checked with Playwright on a real build: the banner is there after a client-side navigation, the link points to the page that is open, the German page gets the German text, and the released site has no banner.
- Finding: files next to the pages are published under `/docs/` (`docs/latest/assets/marshal.css` is served at `<base>docs/assets/marshal.css`), so the committed link `/marshal/assets/marshal.css` returned 404 on the live site. `head.yaml` now uses `/marshal/docs/assets/marshal.css`; the `v0.1.0` docs keep the old link until the next release.
- The `CLAY_TITLE` fallback is not needed.

**Two builds, not two Clay versions.** Clay always serves `docs/latest/` at the root, has no "next" concept, and shows its version banner only on older versions (checked in its source, `app/layouts/default.vue`). So `/marshal/` and `/marshal/next/` are two independent Clay sites in one Pages upload. The released site's switcher lists the API versions (for example 1.1 and 1.0). The `/next/` site has no older version folders, so it has no switcher and no link back other than the banner. Search covers each site on its own.
5. It uploads `<site>/public` as the one Pages artifact.

This happens after the one-time move of master's docs into `docs/latest/` (`clay version` first run, separate commit, with `clay.yaml` `version: "1.0"`). Nothing frozen is committed (`docs/1.0/` etc. stay untracked; `.gitignore` lists `docs/*/` except `docs/latest/`, `docs/_diagrams/` and the asset folders, kept exact).

*Alternative:* commit the frozen copies (Clay's normal way). Rejected: it depends on someone running `clay version` before editing, the error the user wants to rule out. *Alternative:* a separate repository or branch for `/next/`. Rejected: Pages serves one site per repository.

### D6. Image publishing

`docker/setup-buildx-action`, `docker/login-action` (GHCR with `GITHUB_TOKEN`), `docker/metadata-action` (tags `x.y.z`, `x.y`, `latest`; OCI labels) and `docker/build-push-action` with `platforms: linux/amd64`, `build-args: VERSION, REVISION` and `cache-from/to: type=gha`. The `Dockerfile` gains `ARG VERSION=0.0.0-dev` and passes `-p:Version=$VERSION` to `dotnet publish`. CI's `docker build` uses the same action with `push: false` and `load: false`. Action versions are pinned to the majors current when this is built (look them up then; the docs workflow uses `checkout@v7`, `setup-node@v7` and `upload-pages-artifact@v5`).

### D7. `marshal init`

New interfaces, each with one v1 implementation:

- `ISetupPrompter` (`Ask(SetupQuestion)`, which returns the answer as a string, plus `Confirm`, `AskSecret`, `Info`). The setup interfaces live in `Marshal.Abstractions/Setup`. v1 implementations: `ConsolePrompter` (reads from the console, hides secret input) and `AnswersPrompter` (non-interactive: options plus `--answers <file.yaml>`, secrets from `--secret <name>=@<file>` or `-` for stdin). Tests use a scripted fake from `Marshal.Testing`.
- `ISetupWriter` (writes files, honours keep or overwrite, sets mode and owner). v1: `FileSetupWriter`. Tests: an in-memory fake.
- `ITerminal` (write, read a key, read a line, is-interactive, supports-color, width). v1: `SystemTerminal` over `Console`. Tests: a fake that records the output and plays back keys.

**Look.** `ConsolePrompter` draws through a small hand-written `TerminalRenderer` modelled on Clay's CLI (`lib/progress.ts`, no UI library there either): a bold title after a gray `┌`, a gray `│` gutter, `◆` on the open question, an answered question collapsed into `●  Question  answer`, `▲` warnings in yellow, `✖` errors in red, `ℹ` notes in gray, and a closing `└` summary. Choices are a list moved with the arrow keys, with `›` on the current entry; secrets show `•` per character. The accent is Marshal's ember (`#FF8A3D`, from `web/src/ui/tokens.css`) where Clay uses sage. It uses 24-bit color when `COLORTERM` says so and the nearest 256-color code otherwise. With `NO_COLOR`, or without a TTY, it writes the same lines with no escape codes, and choices become numbered prompts. *Alternative:* `Spectre.Console`. Rejected: a new dependency for a few hundred lines of code, and its look differs from the docs tool the project already uses.

`InitCommand` in `Marshal.Api/Cli` runs `SetupWizard` (questions to a `SetupAnswers` record), then `SetupRenderer`, which turns the answers into files. `marshal.yaml` and the other config files start from the example config embedded in the image (`/app/config.example`, copied by the Dockerfile from `deploy/config.example/`) and are changed through `IYamlPatcher`, so the comments stay. `compose.yaml` comes from an embedded template with the version filled in. Validation: `SetupValidator` builds the same configuration and services as the host's config stage and calls `ConfigurationStage.Check` with the written folder as `/config` and `secrets/` as the secrets path. `ConfigurationStage` already needs no database or resolved secrets. `--print-api-version` and the export flags sit in the same dispatch. The command is dispatched in `MarshalCli.IsCommand`. No new model-facing tools.

**Secret file ownership.** Docker Compose bind-mounts file secrets with the host file's owner and mode. A 600 file owned by the host user can't be read by `app` in the container. `install.sh` therefore runs the wizard with `--user 0`, and the wizard `chown`s every secret file to the image's `app` UID/GID (read from `/etc/passwd` in the image) with mode 600. `config/` and `compose.yaml` get the invoking host UID (passed as `--host-uid`) so the operator can edit them. *Alternative:* `MARSHAL_SECRET_*` variables in an env file. Rejected: they show up in `docker inspect`, and the secrets guide prefers files.

### D8. `install.sh`

POSIX `sh`, no bashisms, checked with `shellcheck` in CI. The release replaces a `MARSHAL_VERSION=__VERSION__` placeholder with the version (asset copy only, the repository file keeps the placeholder and defaults to `latest`). Prompts read from `/dev/tty`, and `docker run -it ... </dev/tty` keeps the wizard interactive under `curl | sh`. The script refuses to run as root unless `--allow-root` is given, prints every Docker command before running it, and finally asks whether to run `docker compose up -d`. `install.sh` and `update.sh` carry the same small style block inline (they run alone, so nothing is copied at release). `scripts/style.test.mjs` checks that both copies match `scripts/style.sh`. The block prints the gutter, markers and colors with `printf`, following `NO_COLOR` and `[ -t 1 ]` like the renderer.

### D9. `update.sh`, `marshal backup` and config migrations

**Flow** (host side, POSIX `sh`, same rules as D8):
1. Reads the current version from the `image:` line of the `marshal` service in `compose.yaml`; refuses a tag it can't parse, such as `latest`.
2. Lists releases with `curl` from the public GitHub REST API (`/repos/lGruenzweilHTL/marshal/releases`, no token). It picks the newest non-prerelease with the same major, or `--to`; a higher major needs `--major`.
3. Downloads the target's `update.sh`; if it differs, `exec`s it with the same arguments plus `--resumed`.
4. Prints the changelog sections in between (taken from each release body) and asks.
5. Pulls the target image first, so a failed pull stops before anything changes. Then backs up: `docker compose exec -T marshal marshal backup --label pre-<target>`, then copies `compose.yaml` and `config/` to `backups/<stamp>/`. Secret files stay where they are, because the update never touches them.
6. Runs `docker run --rm --user 0 -v "$PWD:/out" <target image> migrate-config --from <current> --dir /out/config --host-uid <uid>`.
7. Rewrites the tag on that `image:` line with `sed` (only that line, with a check that exactly one line changed), then runs `docker compose up -d` (the image is already pulled).
8. Polls `GET /health` for up to 3 minutes with bash's `/dev/tcp` inside the container (`docker compose exec -T marshal`), because the runtime image has no `curl`; it does not depend on the published port. After success, the installed `update.sh` is replaced with the target's copy.
9. On failure: restores the copied files, then runs `docker compose up -d` with the old tag. If the log of the failed start contains "Applied N pending database migrations", it prints the restore steps from the backups guide.

**`marshal backup`** (`BackupCommand`): runs the existing backup job (the same code as `system-backup`) through the CLI dispatch, with a folder suffix `-manual` or `-<label>`. That suffix doesn't match the dated pattern, so `backupCopies` pruning never deletes it.

**Config migrations** (new in `Marshal.Core/Configuration/Migrations`):
- `IConfigMigration` (a `To` version only, `Apply(ConfigFolder, IYamlPatcher) → Result<IReadOnlyList<string>>`, with the changes listed). v1 implementations: none needed yet, so the first release ships an empty list plus a test-only sample migration that proves the runner.
- `ConfigMigrationRunner` orders migrations by `To`, applies those with `current < To <= target`, writes atomically through the existing config file store, then validates like `SetupValidator`. The runner is idempotent: a second run lists no changes.

A breaking config change in a future release then means a migration class with tests, and the update applies it for the operator. That is what makes major upgrades manageable.

*Alternative:* Marshal migrates `/config` itself at startup. Rejected: `/config` is mounted read-only, and an instance that rewrites its own config is exactly what the user wants to avoid.

## Risks / Trade-offs

- [The API test suite makes CI slow, about 10 to 15 minutes] → The .NET job runs projects in parallel per runner core; the `docker build` reuses buildx layer caches. Acceptable for a release cadence measured in days.
- [The `/next/` banner relies on an inline `head.script` that must survive client-side navigation] → Checked in task 4.1: the banner sits outside the app root, so it survives; see D5. Fallback, if a future Clay breaks it: a distinct `title` ("Marshal (unreleased)") via `CLAY_TITLE`, which Clay documents.
- [An update interrupted between the tag rewrite and the health check (power loss, Ctrl-C)] → The backup folder and the old tag are written first; `update.sh --rollback` restores the latest `backups/<stamp>/` by hand. A trap on `INT` and `TERM` runs the rollback.
- [Database migrations are forward-only, so a rollback after a migrated start needs a database restore] → The pre-update `marshal backup` exists for exactly that. The script prints the steps; it doesn't restore the database on its own, because doing that silently risks losing data written since.
- [Unauthenticated GitHub API rate limit (60 requests per hour per IP)] → One request per run; on 403 the script says so and accepts `--to <version>` without a lookup.
- [Freezing old docs runs `clay version` on old tags whose docs may fail `--strict` today] → The released part builds with `--strict`, but old versions get the same Clay major. If a tag's docs fail, the build fails loudly and the fix is a docs patch release; never silently skip a version.
- [The hand-written breaking-change walker misses a case (for example, `oneOf` or `allOf` changes)] → Unknown schema constructs that changed are reported as breaking (fail closed), with a message naming the path, so a person decides. The `v0.1.0` → 0.2.0 diff is a regression test.
- [Additions to a published version change the docs of an old API version] → Accepted: frozen docs come from the last release that shipped that version, which already has the additions.
- [`chown` to the image UID needs the wizard to run as root] → Only `install.sh` starts it that way, in a throwaway container (`--rm`) with only the install folder mounted, and the wizard writes only under `--out`. Without root it writes 600 files owned by the caller and prints the `chown` command to run.
- [GITHUB_TOKEN tags don't trigger other workflows] → Intentional: the release calls `docs.yaml` directly through `workflow_call`.

## Migration Plan

1. Land `ci.yaml` and the gates first (no publishing). Fix whatever they find on master.
2. Move the docs into `docs/latest/` (`npx clay-doc@5 version` first run, `--yes`), set `clay.yaml` `version: "1.0"`, and switch `docs.yaml` to `build-docs-site.mjs`. The released part builds from `v0.1.0` until the first automated release.
3. Add `marshal init`, `install.sh`, `marshal backup`, `migrate-config`, `update.sh`, the Dockerfile changes and `release.yaml`. Create the `release` branch from master. Make the GHCR package public after the first push (a one-time setting by hand).
4. First automated release: bump to `0.2.0`, date the changelog section, then merge master into `release` and push.

Rollback: delete the workflows; the hand-made process in `release-process.md` still works. A bad image is fixed by a new patch release; published tags are never moved.

## Open Questions

- Whether the GHCR package needs the repository linked by hand or the `org.opencontainers.image.source` label is enough (check at the first push).
