# instance-update Specification

## Purpose

Lets an operator move an installation made with `install.sh` to a newer release with one command: backed up, with config changes applied for them, checked afterwards, and rolled back when the new version does not come up, without editing `compose.yaml` by hand.

## Requirements

### Requirement: Update script on the host
`update.sh` SHALL run on the host in the install folder, in a POSIX shell. The setup SHALL place it there. The running Marshal container SHALL NOT change its own image, `compose.yaml` or `/config`; config changes SHALL run in a one-shot container of the target image with only the install folder mounted.

#### Scenario: Installed folder
- **WHEN** `install.sh` finishes
- **THEN** the install folder contains an executable `update.sh` next to `compose.yaml`

### Requirement: Target version
`update.sh` SHALL read the current version from the image tag in `compose.yaml` and update to the newest release with the same major version. `--to <version>` SHALL pick a release, and a release with a higher major version SHALL need `--major`. Before changing anything, it SHALL show the changelog sections between the two versions and ask for confirmation, unless `--yes` is given.

#### Scenario: New major version available
- **WHEN** the install runs 1.4.2, and 1.5.0 and 2.0.0 are released
- **THEN** `update.sh` offers 1.5.0 and says that 2.0.0 needs `--major`

#### Scenario: Already current
- **WHEN** the install runs the newest release of its major version
- **THEN** `update.sh` says so and changes nothing

### Requirement: Script matches the target release
Before updating, `update.sh` SHALL fetch the `update.sh` of the target release and continue with that version if it differs from itself.

#### Scenario: Older script
- **WHEN** an install from 0.2.0 updates to 0.4.0, whose `update.sh` gained a step
- **THEN** the 0.4.0 script runs the update

### Requirement: Backup before the switch
Before the switch, `update.sh` SHALL create a Marshal backup through `marshal backup` in the running container, and copy `compose.yaml` and `config/` to a dated folder in the install folder. A failed backup SHALL stop the update, with nothing changed.

#### Scenario: Backup fails
- **WHEN** `marshal backup` exits non-zero
- **THEN** `update.sh` stops, shows the error, and the install keeps running the old version

### Requirement: Backup command
`marshal backup` SHALL write the same backup as the nightly `system-backup` task, under a name that marks it as manual, and print its folder. It SHALL work while Marshal runs.

#### Scenario: Backup while running
- **WHEN** an operator runs `docker compose exec marshal marshal backup`
- **THEN** a new folder under `/data/backups` holds the database, keys and memory exports, and the command prints its path

### Requirement: Config migration
`marshal migrate-config --from <version> --dir <dir>` in the target image SHALL apply every config change needed between `<version>` and its own version to the files in `<dir>`. It SHALL keep comments and the operator's other edits, and list each change. Without needed changes it SHALL change nothing. It SHALL validate the result like `marshal init` does.

#### Scenario: Renamed key
- **WHEN** the target version renamed a `marshal.yaml` key, and the operator's file sets the old key with a comment above it
- **THEN** the file has the new key with the same value and the comment, and the command lists the rename

### Requirement: Switch and check
`update.sh` SHALL change only the image tag in `compose.yaml`, unless the target release has a newer layout and the operator did not edit the file. It SHALL pull the image, recreate the services and wait for `GET /health` to answer healthy within a time limit. Success SHALL print the new version and where the backup is.

#### Scenario: Successful update
- **WHEN** the new version has the same layout, starts, and `/health` is healthy
- **THEN** `update.sh` reports the new version, and `compose.yaml` differs from before only in the image tag

### Requirement: Rollback
When migration, pull, start or the health check fails, `update.sh` SHALL restore the copied `compose.yaml` and `config/` and start the previous version. If the new version had already migrated the database, it SHALL say so and print how to restore the database from the backup made before the switch.

#### Scenario: New version unhealthy
- **WHEN** the new version does not become healthy in time
- **THEN** `update.sh` restores the previous files, starts the old version, and prints the steps to restore the database from the pre-update backup

### Requirement: Layout of the target release
When the target release has a newer layout, `update.sh` SHALL move an install to it without questions, after the backup and before the restart. A `compose.yaml` the operator edited SHALL keep its content except the image tag; the update SHALL then write the new version next to it and say what is missing. An unavailable port SHALL NOT stop the update.

#### Scenario: LAN install from 0.2.0
- **WHEN** an unedited 0.2.0 install without a domain updates to 0.3.0
- **THEN** Marshal is reachable over HTTPS on the LAN address, and the update prints the link

#### Scenario: Install behind a proxy
- **WHEN** a 0.2.0 install with a domain and trusted proxies updates to 0.3.0
- **THEN** its trust settings are unchanged and logins through the proxy still work

#### Scenario: Edited compose file
- **WHEN** the operator had edited `compose.yaml`
- **THEN** the update runs the new image with the edited file and writes `compose.yaml.new`

### Requirement: Check after the update
After a successful update, `update.sh` SHALL run `marshal check` and show failures as warnings. They SHALL NOT cause a rollback.

#### Scenario: Model server down
- **WHEN** the update succeeds while the model server is off
- **THEN** the update stays, and a warning names the model server
