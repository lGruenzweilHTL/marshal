## ADDED Requirements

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

## MODIFIED Requirements

### Requirement: Switch and check
`update.sh` SHALL change only the image tag in `compose.yaml`, unless the target release has a newer layout and the operator did not edit the file. It SHALL pull the image, recreate the services and wait for `GET /health` to answer healthy within a time limit. Success SHALL print the new version and where the backup is.

#### Scenario: Successful update
- **WHEN** the new version has the same layout, starts, and `/health` is healthy
- **THEN** `update.sh` reports the new version, and `compose.yaml` differs from before only in the image tag
