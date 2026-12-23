---
icon: fa-solid fa-floppy-disk
description: "Check the nightly backup, copy it off the machine, and restore Marshal from it."
---

# Backups and restore

Check the nightly backup, copy it off the machine, and restore Marshal from it.

## Before you start

- You can reach the `/data` and `/config` volumes and run `docker compose` on the host.
- Volume layout: [volumes and layout](../installation/volumes-and-layout.md).

## What the nightly backup contains

A system task `system-backup` runs on `maintenance.backupSchedule` (default `0 3 * * *`, in the owner's time zone). It writes a folder `/data/backups/<yyyyMMdd-HHmmss>` (UTC stamp):

| File | Content |
|---|---|
| `marshal.db` | Online copy of the SQLite database (`VACUUM INTO`), written while Marshal runs. |
| `keys/` | Copy of `/data/keys`, the Data Protection keys. Without them, secrets stored encrypted in the database cannot be decrypted after a restore. |
| `tls/` | Copy of `/data/tls`, the [local HTTPS certificate](../installation/tls-and-domains.md#marshals-own-certificate) with its private keys (only there when `http.localCertificate` is on). Restoring it keeps devices that installed the root working. Treat the backup like the keys: anyone who can read it can read these keys. |
| `memory-<owner>.ndjson` | Memory export per owner: chunks, versions and edges, one JSON object per line, without embeddings. |

Marshal keeps the newest `maintenance.backupCopies` dated folders (default 7) and deletes older ones. Other folders in `/data/backups` are never touched. Two more system tasks run nightly: `system-consolidation` (memory summaries, `30 2 * * *`) and `system-retention` (`30 3 * * *`), which deletes run step payloads older than `payloadRetention` (30 days) and run metadata older than `metadataRetention` (365 days). Memory chunks are never purged. All keys are in [`maintenance`](../configuration/marshal-yaml/maintenance.md).

The backup does not contain `/config` (keep it in git), the artifact store, printer snapshots, the notes repository or secrets supplied by environment variables or `/run/secrets` files. Back those up separately.

## Steps

::: steps
1. **Check that backups run**

   Open **Tasks**: `system-backup` shows its latest result, for example `Backup 20261011-010000: database, keys and 1 memory exports; 0 older backups deleted.` Or list the folder.

   ```sh
   docker compose exec marshal ls /data/backups
   ```

   If the keys folder is missing, the result says `no keys (none yet)` and the log has `No Data Protection keys at /data/keys to back up`.

2. **Copy backups off the host**

   Mount `/data/backups` or copy it regularly with your usual tool. A backup on the same disk does not protect against disk failure.

   ```sh
   rsync -a <docker-volume-path>/backups/ <backup-host>:/backups/marshal/
   ```

3. **Run a backup now**

   Run the command. It writes the same backup as the nightly task and prints the folder:

   ```sh
   docker compose exec marshal marshal backup
   ```

   The folder is `/data/backups/<yyyyMMdd-HHmmss>-manual`. Add `--label <name>` to name it (`...-<name>`). The nightly rotation never deletes such a folder, so delete it yourself when you no longer need it. You can also ask Marshal to run the `system-backup` task (`tasks_run_now`), or wait for the schedule. [`update.sh`](../installation/upgrading.md) runs this command before every update. See [`marshal backup`](../reference/cli.md#marshal-backup).

4. **Restore into a new or broken instance**

   1. Stop Marshal.

      ```sh
      docker compose stop marshal
      ```

   2. Choose the backup folder `<stamp>` you want.
   3. Replace the database and keys in the data volume. Remove old SQLite side files so no stale journal is applied.

      ```sh
      rm -f <data>/marshal.db <data>/marshal.db-wal <data>/marshal.db-shm
      cp <backup>/<stamp>/marshal.db <data>/marshal.db
      rm -rf <data>/keys
      cp -r <backup>/<stamp>/keys <data>/keys
      # only when the backup has a tls folder (local HTTPS certificate)
      rm -rf <data>/tls
      cp -r <backup>/<stamp>/tls <data>/tls
      ```

   4. Restore your `/config` files and any secrets in `/run/secrets` or environment variables.
   5. Start Marshal. Pending database migrations run at startup.

      ```sh
      docker compose up -d marshal
      ```

   > [!IMPORTANT]
   > Restore `marshal.db` and `keys/` together. A database restored without its keys loses every secret stored in the web UI.

   > [!NOTE]
   > The memory NDJSON export is a portable copy of memory. Marshal has no command or screen that imports it. Restoring `marshal.db` restores memory, including embeddings. If you change the embedding model, Marshal re-embeds all memory at the next start.
:::

## Check that it works

Open the web UI, sign in, and check **System** for health, **Memory** for your chunks and **Tasks** for your tasks. `GET /health` returns `status` `healthy`.

## Related

::: cards
- [Upgrading](../installation/upgrading.md)
- [Data directory](../reference/data-directory.md)
- [Secrets](secrets.md)
- [Troubleshooting](troubleshooting.md)
:::
