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
`marshal init` SHALL run in a one-shot container with only the install folder mounted, and a folder with secret values mounted read-only when the operator passes one. It SHALL never run inside a running Marshal instance. The running instance SHALL NOT have access to `compose.yaml`, `secrets/` as a folder, or `update.sh`. It SHALL mount `config/` writable only when the operator chose that.

#### Scenario: Install flow
- **WHEN** `install.sh` runs the wizard
- **THEN** it starts a container that is removed on exit, and the running instance never writes setup files

### Requirement: Terminal presentation
The wizard and the scripts SHALL use one terminal style: a title line, a gutter down the left, a marker per question, finished answers kept as one summary line each, yellow warnings, red errors and a closing summary. Choices SHALL be picked with the arrow keys and secrets typed hidden. Without a terminal, or with `NO_COLOR` set, the output SHALL be plain text with the same lines and no escape codes.

#### Scenario: Answered question
- **WHEN** the operator picks Ollama as the model provider
- **THEN** the question collapses into one line with a finished marker, the question and the answer, and the next question appears below it

#### Scenario: Piped output
- **WHEN** `marshal init --non-interactive` writes into a file
- **THEN** the file contains no escape codes

### Requirement: Setup wizard
`marshal init --out <dir>` SHALL ask, in this order, for the language, a real or a demo instance, Home Assistant, the models, how Marshal is reached, the config editor and more services. A demo instance SHALL skip Home Assistant and services. Every question SHALL have a default, and an answer SHALL be checked when it is given. The time zone SHALL be set without a question, from Home Assistant or else from the host.

#### Scenario: Invalid proxy address
- **WHEN** the operator enters `10.0.0.300` as the proxy's address
- **THEN** the wizard says the address is invalid and asks again

#### Scenario: Demo instance
- **WHEN** the operator picks a demo instance
- **THEN** the written config enables demo mode and configures no integration

#### Scenario: Time zone
- **WHEN** Home Assistant is skipped on a host in `America/New_York`
- **THEN** the written config has the time zone `America/New_York`

#### Scenario: Separate embedding server
- **WHEN** the operator picks an OpenAI-compatible server that serves only a chat model
- **THEN** they can name another server or a bundled Ollama for the memory model

### Requirement: Files written by the wizard
The wizard SHALL write `update.sh` (the version of its own release, executable), `compose.yaml` (the image pinned to its own version, secrets wired as Docker secrets, log rotation), `config/` based on the example configuration with the answers filled in and its comments kept, and one file per secret in `secrets/` with mode 600, owned by the user Marshal runs as in the image. `config/` SHALL contain only secret names, never secret values, and no active examples that name devices.

#### Scenario: Home Assistant token
- **WHEN** the operator enters a Home Assistant token
- **THEN** `secrets/ha_token` holds the token with mode 600, `config/marshal.yaml` refers to it by name, and no file in `config/` contains the token

#### Scenario: NVIDIA GPU found
- **WHEN** `install.sh` finds the NVIDIA runtime and the operator picks the bundled Ollama
- **THEN** the Ollama service in `compose.yaml` uses the GPU

### Requirement: Existing files are kept
In a folder that holds files but no complete install, the wizard SHALL NOT overwrite an existing file unless the operator confirms for that file or passes `--force`. `--force` SHALL back up what it replaces.

#### Scenario: Re-running in an installed folder
- **WHEN** `marshal init` runs in a folder with a complete install
- **THEN** it changes settings as described in "Changing settings", and a file without changed settings stays as it is

#### Scenario: Folder with a foreign file
- **WHEN** the folder has only a `compose.yaml` of something else, and the operator declines to overwrite it
- **THEN** that file is unchanged and the setup says that it is not finished

### Requirement: Result validated before finishing
Before reporting success, the wizard SHALL validate the written configuration with the same rules Marshal applies at startup. A validation error SHALL be shown with the config key, and the wizard SHALL exit with a non-zero code.

#### Scenario: Valid result
- **WHEN** the wizard finishes with valid answers and was not started by `install.sh`
- **THEN** it reports success and prints the remaining steps with real addresses

### Requirement: Non-interactive mode
`marshal init --non-interactive` SHALL take every answer from command-line options or an answers file, ask nothing, use the defaults for missing answers, and fail with a list of missing required answers. It SHALL read secret values only from files or standard input, never from command-line options. `install.sh` SHALL accept a folder of secret files on the host.

#### Scenario: Missing required answer
- **WHEN** `marshal init --non-interactive --provider anthropic` runs without an API key file
- **THEN** it exits non-zero, names the missing `anthropic` key secret, and writes nothing

#### Scenario: Secrets from the host
- **WHEN** `install.sh --secrets ./my-secrets` runs non-interactively and the folder has `ha_token`
- **THEN** the value is used, and the folder is not changed

### Requirement: How Marshal is reached
The setup SHALL ask how browsers reach Marshal: only on the LAN, through a domain without an existing proxy, or through an existing reverse proxy. The public URL SHALL always be set to the matching address. Port 8080 SHALL stay available for clients with a token.

#### Scenario: Home Assistant on the LAN
- **WHEN** any of the three ways is chosen
- **THEN** Home Assistant can call Marshal with a token at `http://<LAN address>:8080`

### Requirement: HTTPS set up by the installer
For the LAN, the setup SHALL enable Marshal's own certificate for the host's LAN address, its name and `localhost`. For a domain it SHALL add a proxy that gets a public certificate. For an existing proxy it SHALL ask where the proxy runs and set the matching trusted address.

#### Scenario: LAN only
- **WHEN** the operator picks LAN and confirms the detected address `10.0.0.35`
- **THEN** the admin account can be created at `https://10.0.0.35:8443/` after accepting the certificate

#### Scenario: Proxy on the same host
- **WHEN** the operator says that the existing proxy runs on this host
- **THEN** a login through that proxy works without further configuration

#### Scenario: Domain without a proxy
- **WHEN** the operator enters a domain
- **THEN** the setup cannot be finished without the bundled proxy or a trusted address

### Requirement: Host facts
`install.sh` SHALL detect the LAN address, time zone, NVIDIA runtime, free disk space, memory and used ports of the host and pass them to the wizard. The LAN address SHALL be shown as a default that can be changed. A port that is taken SHALL be reported before anything is written, with the choice of another one.

#### Scenario: Port taken
- **WHEN** another program uses port 8443
- **THEN** the wizard says so and asks for another port

#### Scenario: Several networks
- **WHEN** the host has a LAN address and Docker bridge addresses
- **THEN** the suggested address is the LAN address

### Requirement: Answers are tested
The wizard SHALL test Home Assistant, model servers and services with the given answers where that is possible before the start. A failed test SHALL show the reason and offer to continue, try again or go back. It SHALL NOT block the setup and SHALL NOT repeat a failed login by itself. An address that points to the container itself SHALL be changed to the host's address, with a note.

#### Scenario: Wrong Home Assistant token
- **WHEN** Home Assistant refuses the token
- **THEN** the wizard says that the token is invalid and offers to continue, try again or go back

#### Scenario: Token without administrator rights
- **WHEN** the token belongs to a user who is not an administrator
- **THEN** the wizard says that an administrator's token is needed

#### Scenario: Local model server
- **WHEN** the operator enters `http://localhost:11434`
- **THEN** the written address reaches the host from the Marshal container

### Requirement: Going back
The operator SHALL be able to go back to any earlier question, with the earlier answer as the default. Before writing, the wizard SHALL show all answers without secret values and let the operator change any of them.

#### Scenario: Slow local models
- **WHEN** no NVIDIA GPU is found and the operator picked Ollama
- **THEN** the wizard warns that replies will be slow, and going back lets them pick another provider

### Requirement: Connect more services
The wizard SHALL offer an optional step that lists every service built into Marshal, custom MCP servers and a plugin quickstart. It SHALL ask for the settings of each chosen service. For services that can only be connected later it SHALL link to the instructions. Single sign-on SHALL be added next to the local login, and its redirect address SHALL be shown.

#### Scenario: SearXNG without JSON
- **WHEN** the entered SearXNG server does not allow JSON results
- **THEN** the wizard says which SearXNG setting to change

#### Scenario: Custom MCP server
- **WHEN** the operator adds an MCP server by URL with a token
- **THEN** it is configured as untrusted, and the token is only in `secrets/`

#### Scenario: Plugin quickstart
- **WHEN** the operator picks the plugin quickstart
- **THEN** an example plugin is in `config/plugins/`, inactive until an admin approves it

### Requirement: Config editor choice
The wizard SHALL ask whether admins may change the configuration in the web UI. With yes, saving in the config editor SHALL work, and the host user SHALL keep write access. With no, `config/` SHALL be mounted read-only.

#### Scenario: Editor enabled
- **WHEN** the operator answers yes
- **THEN** an admin can save `marshal.yaml` in the web UI, and the host user can still edit the file

### Requirement: Changing settings
Running the setup in an existing install SHALL use the current values as defaults, back up `compose.yaml` and `config/`, and write only what changed: a key of an existing file is changed or removed only when the answer behind it changed. It SHALL keep comments and other edits. A `compose.yaml` the operator edited SHALL NOT be overwritten; the setup SHALL write its version next to it and say what differs. The setup SHALL NOT report success for answers it did not apply.

#### Scenario: One setting changed
- **WHEN** the operator runs the installer again and changes only the standard model
- **THEN** only that model changes in `config/marshal.yaml`

#### Scenario: Edited compose file
- **WHEN** the operator had added a service to `compose.yaml`
- **THEN** the file is unchanged, and the new version is in `compose.yaml.new`

#### Scenario: Hand-written token name
- **WHEN** `config/mcp/search.yaml` names `authTokenSecret: search_token` and the operator reruns the setup or updates without changing that server
- **THEN** the file is unchanged

### Requirement: Complete start
After the operator agrees to start, `install.sh` SHALL download the images and the chosen Ollama models with visible progress, start Marshal, wait until it is healthy, open every address it will print, and run `marshal check`. It SHALL say "running" only when Marshal is healthy. When Marshal does not start, it SHALL show the container state, the last log lines and the next step. It SHALL exit with 0 when everything works, 2 when Marshal runs with open problems, and 1 when it does not run.

#### Scenario: Fresh install with Ollama
- **WHEN** the installer finishes without a problem
- **THEN** the first chat message after creating the admin account gets a reply

#### Scenario: Crash loop
- **WHEN** Marshal exits right after the start
- **THEN** the installer shows the error from the log and does not say that Marshal is running

### Requirement: Ending
The installer SHALL end with one summary: the tested links with real addresses, a note when the browser will warn about the certificate, the setup code, a token for Home Assistant with its address and the remaining steps there, everything that does not work yet with its fix, where backups are, and the update command. An existing Home Assistant token SHALL NOT be replaced.

#### Scenario: LAN install
- **WHEN** the installer finishes on a host with the address `10.0.0.35`
- **THEN** it prints `https://10.0.0.35:8443/` and `https://localhost:8443/`, and no placeholder
