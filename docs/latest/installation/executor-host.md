---
icon: fa-solid fa-terminal
order: 60
description: "Run the separate executor host so Marshal can start coding sessions with Claude Code in sandbox containers."
---

# Executor host

Run the separate executor host so Marshal can start coding sessions with Claude Code in sandbox containers.

## Before you start

- A separate machine, VM or rootless Docker (or Sysbox) daemon. Marshal never gets a Docker socket and never reads the repositories itself.
- Git repositories checked out on that host.
- An Anthropic API key for the sandbox.

## How it works

Marshal calls the host over HTTP with a bearer token. For each session the host creates a branch `marshal/<id>` and a clone of only that branch, and runs `claude -p` in a throwaway container on a Docker network. The container sees nothing but the clone: not your repository, not its git directory and not the address of its remote. It has no capabilities, cannot gain privileges, and has a memory and a process limit. When the session ends, the host copies the clone's files to the branch and never runs git, hooks or filters with the clone's own settings. Commits the agent made become one commit, and repositories inside the clone are left out and named in the notes. The host reports back to Marshal with a per-session callback token. A finished session becomes a code proposal you review in the web interface. Merging happens on the host, without pushing. Rejecting deletes the branch. Files written to `.marshal/artifacts/` in the clone are uploaded as artifacts. The sandbox runs as the same user as the host.

## Steps

::: steps
1. **Build the images**

   ```sh
   docker build -f src/Marshal.ExecutorHost/Dockerfile -t marshal-executor-host .
   docker build -t marshal-claude-sandbox src/Marshal.ExecutorHost/sandbox
   ```

2. **Create files on the host**

   - `executor_host_token`: a long random string. The same value becomes a secret in Marshal.
   - `sandbox.env`: the sandbox environment, for example one line `ANTHROPIC_API_KEY=<key>`. Docker passes it to sandboxes; the host never reads it.
   - A Docker network `marshal-sandbox` whose egress is limited to what you allow (for example through an allowlist proxy). The repository does not provide the proxy.

3. **Run the host**

   ```yaml
   services:
     executor-host:
       image: marshal-executor-host
       restart: unless-stopped
       ports:
         - "8080:8080"
       environment:
         ExecutorHost__MarshalUrl: http://marshal.lan:8080/
         DOCKER_HOST: <rootless docker socket>
       volumes:
         - /srv/repos:/srv/repos
         - /srv/worktrees:/srv/worktrees
         - ./secrets:/run/secrets:ro
   ```

   The path of `/worktrees` must be identical on the Docker host and in the container, because sandboxes mount the clones by path. Set the options to those paths:

   The repositories and worktrees must belong to the user the host runs as (uid 1654 in the image), who must also reach the Docker socket. Do not run the host as root: the sandbox then keeps the image's user and cannot write its clone.

   | Option (`ExecutorHost__...`) | Default | Description |
   |---|---|---|
   | `MarshalUrl` | none, required | Marshal's absolute URL as seen from the host |
   | `TokenFile` | `/run/secrets/executor_host_token` | File with Marshal's token; re-read on each request |
   | `RepositoriesRoot` | `/repos` | Subdirectories are the repositories |
   | `WorktreesRoot` | `/worktrees` | Per-session clones |
   | `Image` | `marshal-claude-sandbox` | Sandbox image |
   | `Network` | `marshal-sandbox` | Sandbox network |
   | `EnvFile` | `/run/secrets/sandbox.env` | Sandbox environment file |
   | `MaxTurns` | `50` | Claude Code turn limit |
   | `MaxBudgetUsd` | `5` | Budget per session |
   | `MemoryLimitMb` | `4096` | Memory limit of a sandbox, in MiB |
   | `PidsLimit` | `512` | Limit of processes and threads in a sandbox |

   The two limits need a Docker daemon that can enforce them (with rootless Docker: cgroup v2 delegated to the user).

   The host answers `GET /health` without authentication.

4. **Configure Marshal**

   Store the token as the secret `executor_host_token`, then add to `marshal.yaml`:

   ```yaml [/config/marshal.yaml]
   executors:
     callbackBaseUrl: http://marshal:8080/
     claudeCode:
       url: http://executor-host:8080/
       tokenSecret: executor_host_token
       repositories:
         - name: marshal
           description: this project
   ```

   `name` is a directory below `RepositoriesRoot`. `callbackBaseUrl` is Marshal as the host sees it. The tool `tasks.run_executor` stays hidden until `executors.claudeCode.url` is set. Restart Marshal.
:::

## Check that it works

```sh
curl http://executor-host:8080/health
```

returns `{"status":"ok"}`. Ask Marshal for a small coding task and review the resulting proposal.

## Related

::: cards
- [Concepts: security model](../concepts/security-model.md)
- [Approvals](../guides/tasks/approvals.md)
:::
