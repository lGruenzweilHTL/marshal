# instance-setup Specification

## Purpose

Lets an operator set up a working Marshal installation from the published image with one command and a few questions, without cloning the repository or learning the config format first, and without secrets ending up in `/config`.

## Requirements

### Requirement: Install script
`install.sh` SHALL run in a POSIX shell, also when piped from `curl`. It SHALL check that Docker and Docker Compose are available, ask for an install folder (default `./marshal`), pull the Marshal image of its own release version, and run `marshal init` in that image with the folder mounted. It SHALL read answers from the terminal, not from the pipe. It SHALL NOT start Marshal unless the operator agrees.

#### Scenario: Docker missing
- **WHEN** `install.sh` runs on a host without `docker`
- **THEN** it exits with an error that says Docker is needed and links to the installation docs, without writing files

#### Scenario: Piped install
- **WHEN** an operator runs `curl -fsSL <release asset URL> | sh`
- **THEN** the wizard asks its questions on the terminal and writes the files into the chosen folder

### Requirement: Setup runs outside the instance
`marshal init` SHALL run in a one-shot container with only the install folder mounted, never inside a running Marshal instance. The running instance SHALL mount `config/` read-only by default and never write its own setup files.

#### Scenario: Install flow
- **WHEN** `install.sh` runs the wizard
- **THEN** it starts a container that is removed on exit, and no Marshal instance is running while the files are written

### Requirement: Terminal presentation
The wizard and the scripts SHALL use one terminal style: a title line, a gutter down the left, a marker per question, finished answers kept as one summary line each, yellow warnings, red errors and a closing summary. Choices SHALL be picked with the arrow keys and secrets typed hidden. Without a terminal, or with `NO_COLOR` set, the output SHALL be plain text with the same lines and no escape codes.

#### Scenario: Answered question
- **WHEN** the operator picks Ollama as the model provider
- **THEN** the question collapses into one line with a finished marker, the question and the answer, and the next question appears below it

#### Scenario: Piped output
- **WHEN** `marshal init --non-interactive` writes into a file
- **THEN** the file contains no escape codes

### Requirement: Setup wizard
`marshal init --out <dir>` SHALL ask, in this order, for the language, the model provider (Ollama, Anthropic or an OpenAI-compatible server) with URL and model names, the Home Assistant URL and token, the public domain and trusted proxies, the login provider (`local` or `oidc`), demo mode, and optional integrations. Every question SHALL have a default, and an answer SHALL be checked when it is given.

#### Scenario: Invalid proxy address
- **WHEN** the operator enters `10.0.0.300` as a trusted proxy
- **THEN** the wizard says the address is invalid and asks again

#### Scenario: Demo instance
- **WHEN** the operator picks demo mode and skips Home Assistant and all integrations
- **THEN** the written config enables demo mode and leaves those integrations unconfigured

### Requirement: Files written by the wizard
The wizard SHALL write `update.sh` (the version of its own release, executable), `compose.yaml` (the image pinned to its own version, `./config` and the data volume mounted, secrets wired as Docker secrets), `config/` based on the example configuration with the answers filled in and its comments kept, and one file per secret in `secrets/` with mode 600, owned by the user Marshal runs as in the image. `config/` SHALL contain only secret names, never secret values.

#### Scenario: Home Assistant token
- **WHEN** the operator enters a Home Assistant token
- **THEN** `secrets/ha_token` holds the token with mode 600, `config/marshal.yaml` refers to it by name, and no file in `config/` contains the token

### Requirement: Existing files are kept
The wizard SHALL NOT overwrite an existing `compose.yaml`, `config/` file or secret file unless the operator confirms for that file or passes `--force`.

#### Scenario: Re-running in an installed folder
- **WHEN** `marshal init` runs in a folder that already has `config/marshal.yaml`, and the operator declines to overwrite it
- **THEN** that file is unchanged and the wizard says which files it kept

### Requirement: Result validated before finishing
Before reporting success, the wizard SHALL validate the written configuration with the same rules Marshal applies at startup. A validation error SHALL be shown with the config key, and the wizard SHALL exit with a non-zero code.

#### Scenario: Valid result
- **WHEN** the wizard finishes with valid answers
- **THEN** it reports success and prints the next steps: start with `docker compose up -d`, open the setup page to claim the admin account, and connect Home Assistant

### Requirement: Non-interactive mode
`marshal init --non-interactive` SHALL take every answer from command-line options or an answers file, ask nothing, use the defaults for missing answers, and fail with a list of missing required answers. It SHALL read secret values only from files or standard input, never from command-line options.

#### Scenario: Missing required answer
- **WHEN** `marshal init --non-interactive --provider anthropic` runs without an API key file
- **THEN** it exits non-zero, names the missing `anthropic` key secret, and writes nothing
