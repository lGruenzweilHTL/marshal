#!/bin/sh
# Marshal update script: moves this installation to a newer release.
#
#   ./update.sh [--to <version>] [--major] [--yes]
#   ./update.sh --rollback [--yes]
#
#   --to <version>   update to this release (default: the newest release with the same major version)
#   --major          allow a release with a higher major version
#   --yes            do not ask for confirmation
#   --rollback       go back to the state before the last update (compose.yaml and config/ from backups/)
#
# It reads the version from the image tag of the marshal service in compose.yaml, shows the changelog sections in between,
# backs up (marshal backup in the running container, plus compose.yaml and config/ into backups/<date>/), applies config
# changes in a one-shot container of the new image, changes only that image tag, restarts and waits for GET /health.
# When something fails it puts the old files back and starts the old version again.
#
# Needs: Docker with Compose, curl, and Marshal running (the backup runs inside it).
#
# For tests only (leave unset): MARSHAL_RELEASES_URL replaces the GitHub releases API URL (a file:// URL works),
# MARSHAL_ASSET_BASE replaces the base of the release downloads (<base>/v<version>/update.sh), and
# MARSHAL_HEALTH_TIMEOUT sets the seconds to wait for /health (default 180).
#
# The release replaces the placeholder in the next line with the version; marshal init does the same when it copies this file.
MARSHAL_VERSION=__VERSION__

set -eu

releases_url=${MARSHAL_RELEASES_URL:-https://api.github.com/repos/lGruenzweilHTL/marshal/releases}
asset_base=${MARSHAL_ASSET_BASE:-https://github.com/lGruenzweilHTL/marshal/releases/download}
health_timeout=${MARSHAL_HEALTH_TIMEOUT:-180}
guide=https://lgruenzweilhtl.github.io/marshal/guides/backups-and-restore/

# The look of the wizard: copied from scripts/style.sh (a test keeps the copies equal).
# --- style:begin
ui_color=none
if [ -t 1 ] && [ -z "${NO_COLOR:-}" ] && [ "${TERM:-}" != dumb ]; then
  case "${COLORTERM:-}" in
    *truecolor* | *24bit*) ui_color=true ;;
    *) ui_color=256 ;;
  esac
fi
ui_reset=$(printf '\033[0m')
ui_bold=$(printf '\033[1m')

# ui_paint <ember|gray|yellow|red> <text>
ui_paint() {
  case "$ui_color:$1" in
    none:*) printf '%s' "$2" ;;
    true:ember) printf '\033[38;2;255;138;61m%s%s' "$2" "$ui_reset" ;;
    true:gray) printf '\033[38;2;160;160;160m%s%s' "$2" "$ui_reset" ;;
    true:yellow) printf '\033[38;2;229;192;91m%s%s' "$2" "$ui_reset" ;;
    true:red) printf '\033[38;2;232;93;93m%s%s' "$2" "$ui_reset" ;;
    256:ember) printf '\033[38;5;209m%s%s' "$2" "$ui_reset" ;;
    256:gray) printf '\033[38;5;145m%s%s' "$2" "$ui_reset" ;;
    256:yellow) printf '\033[38;5;179m%s%s' "$2" "$ui_reset" ;;
    256:red) printf '\033[38;5;167m%s%s' "$2" "$ui_reset" ;;
  esac
}
ui_strong() {
  if [ "$ui_color" = none ]; then printf '%s' "$1"; else printf '%s%s%s' "$ui_bold" "$1" "$ui_reset"; fi
}
ui_title() { printf '%s  %s\n' "$(ui_paint gray ┌)" "$(ui_strong "$1")"; }
ui_gap() { printf '%s\n' "$(ui_paint gray │)"; }
ui_open() { printf '%s  %s\n' "$(ui_paint ember ◆)" "$(ui_strong "$1")"; }
ui_gutter() { printf '%s  %s\n' "$(ui_paint gray │)" "$1"; }
ui_muted() { ui_gutter "$(ui_paint gray "$1")"; }
ui_prompt() { printf '%s  %s' "$(ui_paint gray │)" "$1"; }
ui_answered() { printf '%s  %s  %s\n' "$(ui_paint ember ●)" "$1" "$(ui_paint ember "$2")"; }
ui_warn() { printf '%s  %s\n' "$(ui_paint yellow ▲)" "$(ui_paint yellow "$1")"; }
ui_error() { printf '%s  %s\n' "$(ui_paint red ✖)" "$(ui_paint red "$1")"; }
ui_info() { printf '%s  %s\n' "$(ui_paint gray ℹ)" "$(ui_paint gray "$1")"; }
ui_summary() { printf '%s  %s\n' "$(ui_paint gray └)" "$(ui_strong "$1")"; }
# --- style:end
tmp=${MARSHAL_UPDATE_TMP:-}
[ -n "$tmp" ] || tmp=$(mktemp -d)
cleanup() { rm -rf "$tmp"; }
trap cleanup EXIT

# 0 while nothing of the install was changed; 1 from the first change until the update succeeded.
touched=0
config_touched=0
backup_dir=
data_backup=
current=
target=
image_repo=

fail() {
  ui_error "$1"
  [ $# -lt 2 ] || ui_info "$2"
  exit 1
}

# Questions come from the terminal.
have_tty() { ( : </dev/tty ) 2>/dev/null; }

ask_yes() {
  default=$2
  if [ "$assume_yes" = 1 ]; then
    return 0
  fi
  have_tty || fail "No terminal to ask on." "Run it in a terminal, or pass --yes."
  ui_gap
  ui_open "$1"
  while :; do
    if [ "$default" = y ]; then ui_prompt "y/n [Y/n]: "; else ui_prompt "y/n [y/N]: "; fi
    IFS= read -r reply </dev/tty || reply=
    case $reply in
      '') [ "$default" = y ]; return ;;
      y | Y | yes | YES) return 0 ;;
      n | N | no | NO) return 1 ;;
    esac
    ui_error "Answer y or n."
  done
}

# run <command ...>: shows the command, then runs it.
run() {
  ui_gutter "$(ui_paint gray "\$ $*")"
  "$@"
}

# vnum 1.4.2 -> 001004002, to compare versions as numbers.
vnum() { printf '%s' "$1" | awk -F. '{ printf "%03d%03d%03d", $1, $2, $3 }'; }
vmajor() { printf '%s' "${1%%.*}"; }

# The line number and the value of the image line of the marshal service in compose.yaml.
marshal_image_line() {
  awk '
    /^services:/ { s = 1; next }
    s && /^  marshal:[ \t]*(#.*)?$/ { m = 1; next }
    m && /^  [^ #]/ { m = 0 }
    m && /^    image:[ \t]/ {
      v = $0
      sub(/^    image:[ \t]*/, "", v)
      sub(/[ \t]*#.*$/, "", v)
      gsub(/["\047]/, "", v)
      print NR "\t" v
      exit
    }' compose.yaml
}

# The releases as lines: <version> <TAB> <draft> <TAB> <prerelease> <TAB> <body, escaped>, read from the pretty-printed JSON.
parse_releases() {
  awk '
    /^    "tag_name": "/ { t = $0; sub(/^    "tag_name": "/, "", t); sub(/".*$/, "", t); sub(/^v/, "", t) }
    /^    "draft": / { d = ($0 ~ /true/) ? 1 : 0 }
    /^    "prerelease": / { p = ($0 ~ /true/) ? 1 : 0 }
    /^    "body": "/ { b = $0; sub(/^    "body": "/, "", b); sub(/",?[ \t]*$/, "", b) }
    /^  \},?[ \t]*$/ { if (t != "") printf "%s\t%d\t%d\t%s\n", t, d, p, b; t = ""; d = 0; p = 0; b = "" }
  '
}

# Prints the change log of a release body: JSON escapes undone.
print_body() {
  printf '%s\n' "$1" | sed 's/\\r//g; s/\\n/\
/g; s/\\"/"/g; s/\\\\/\\/g' | while IFS= read -r line; do
    ui_gutter "$line"
  done
}

# --- health:begin
health_ok() {
  health_reply=$(docker compose exec -T marshal bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET /health HTTP/1.0\r\nHost: localhost\r\n\r\n" >&3 && head -n 1 <&3' 2>/dev/null) || return 1
  case $health_reply in *" 200 "*) return 0 ;; esac
  return 1
}

# The state of the marshal container: "<status> <restarting> <restart count>", for example "running false 0".
marshal_container_state() {
  health_container=$(docker compose ps -a -q marshal 2>/dev/null | head -n 1) || return 1
  [ -n "$health_container" ] || return 1
  docker inspect -f '{{.State.Status}} {{.State.Restarting}} {{.RestartCount}}' "$health_container" 2>/dev/null
}

# 0 when /health answers 200, 1 after health_timeout seconds, 2 as soon as the container is stopped or in a restart loop.
wait_healthy() {
  health_waited=0
  while [ "$health_waited" -lt "$health_timeout" ]; do
    health_ok && return 0
    health_state=$(marshal_container_state) || health_state=
    case $health_state in
      exited* | dead* | *" true "*) return 2 ;;
    esac
    health_restarts=${health_state##* }
    case $health_restarts in '' | *[!0-9]*) ;; *) [ "$health_restarts" -lt 2 ] || return 2 ;; esac
    sleep 3
    health_waited=$((health_waited + 3))
  done
  return 1
}
# --- health:end

print_database_steps() {
  ui_warn "The new version may already have changed the database. If the old version does not run cleanly, restore the database from the backup made before the update:"
  ui_gutter "docker compose stop marshal"
  ui_gutter "docker compose run --rm --no-deps --user 0 --entrypoint sh marshal -c 'rm -rf /data/marshal.db /data/marshal.db-wal /data/marshal.db-shm /data/keys && cp /data/backups/$1/marshal.db /data/marshal.db && cp -r /data/backups/$1/keys /data/keys && chown -R app:app /data/marshal.db /data/keys'"
  ui_gutter "docker compose up -d"
  ui_info "The backup folders are listed by: docker compose exec marshal ls /data/backups"
  ui_info "Details: $guide"
}

# Puts compose.yaml (and config/ when it was changed) back from backups/<stamp>/, starts the old version and reports.
restore_files() {
  [ -f "$backup_dir/compose.yaml" ] || return 1
  cat "$backup_dir/compose.yaml" >compose.yaml
  if [ "$config_touched" = 1 ] && [ -d "$backup_dir/config" ]; then
    # In place: the running container has config/ mounted, and a new folder would leave it looking at the old one.
    for entry in config/* config/.[!.]*; do
      [ -e "$entry" ] || [ -L "$entry" ] || continue
      rm -rf "$entry"
    done
    cp -pR "$backup_dir/config/." config/
  fi
}

rollback() {
  reason=$1
  ui_error "$reason"
  if [ "$touched" != 1 ]; then
    ui_summary "Nothing was changed."
    exit 1
  fi
  migrated=0
  docker compose logs --no-color marshal 2>&1 | grep -q 'Applied [0-9][0-9]* pending database migrations' && migrated=1 || true
  ui_warn "Putting back compose.yaml and config/ and starting $current again."
  if ! restore_files; then
    ui_error "The copy in $backup_dir is missing; restore compose.yaml and config/ by hand."
    exit 1
  fi
  if run docker compose up -d && wait_healthy; then
    ui_info "$current is running again."
  else
    ui_error "$current did not come up healthy either. Look at: docker compose logs marshal"
    migrated=1
  fi
  if [ "$migrated" = 1 ]; then
    print_database_steps "${data_backup:-<backup folder>}"
  fi
  ui_summary "The update to $target failed; $current is restored."
  exit 1
}

on_signal() {
  trap '' INT TERM
  ui_warn "Interrupted."
  if [ "$touched" = 1 ]; then
    rollback "The update was interrupted."
  fi
  ui_summary "Nothing was changed."
  exit 130
}
trap on_signal INT TERM

to=
major=0
assume_yes=0
rollback_only=0
resumed=0
while [ $# -gt 0 ]; do
  case $1 in
    --to) [ $# -ge 2 ] || fail "--to needs a version."; to=${2#v}; shift 2 ;;
    --major) major=1; shift ;;
    --yes | -y) assume_yes=1; shift ;;
    --rollback) rollback_only=1; shift ;;
    --resumed) resumed=1; shift ;;
    --help | -h) sed -n '2,21p' "$0" 2>/dev/null | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) fail "Unknown option $1." "See --help." ;;
  esac
done

case $MARSHAL_VERSION in __*) MARSHAL_VERSION=dev ;; esac

# Always work in the install folder, wherever the script was started from (a resumed script already is there).
self=$(cd "$(dirname "$0")" && pwd)/$(basename "$0")
[ "$resumed" = 1 ] || case $0 in */*) cd "$(dirname "$0")" ;; esac
[ -f compose.yaml ] || fail "compose.yaml is not next to update.sh." "Run update.sh from the install folder."
command -v docker >/dev/null 2>&1 || fail "Docker is not installed."
docker compose version >/dev/null 2>&1 || fail "The Docker Compose plugin is missing."

[ "$resumed" = 1 ] || ui_title "Marshal update"

parsed=$(marshal_image_line)
[ -n "$parsed" ] || fail "Could not find the image of the marshal service in compose.yaml."
image_line=${parsed%%	*}
image_ref=${parsed#*	}
image_repo=${image_ref%:*}
current=${image_ref##*:}
case $image_ref in *:*) ;; *) current= ;; esac
case $current in
  '' | */*) fail "The image '$image_ref' has no version tag." "Set a version tag such as $image_repo:0.2.0 in compose.yaml, then run update.sh again." ;;
esac
printf '%s' "$current" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$' || fail "Cannot read a version from the tag '$current'." "Set a release tag such as $image_repo:0.2.0 in compose.yaml, then run update.sh again."

# --rollback: back to the files saved by the last update.
if [ "$rollback_only" = 1 ]; then
  [ -d backups ] || fail "There is no backups/ folder: nothing to roll back to."
  last=
  for saved in backups/*/; do
    last=${saved#backups/}
    last=${last%/}
  done
  [ -n "$last" ] && [ -f "backups/$last/compose.yaml" ] || fail "backups/ has no saved compose.yaml."
  backup_dir=backups/$last
  previous=$(awk -v n="$image_line" 'NR == n' "$backup_dir/compose.yaml")
  ui_info "Saved state: $backup_dir ($(printf '%s' "$previous" | sed 's/^ *//'))"
  ask_yes "Put back compose.yaml and config/ from $backup_dir and restart?" n || { ui_summary "Nothing was changed."; exit 0; }
  touched=1
  config_touched=1
  target=$current
  current=$(printf '%s' "$previous" | sed 's/.*://; s/[" ]//g')
  restore_files || fail "Could not restore from $backup_dir."
  if run docker compose up -d && wait_healthy; then
    ui_info "$current is running again."
  else
    ui_error "$current did not become healthy. Look at: docker compose logs marshal"
  fi
  print_database_steps "<backup folder from the update>"
  ui_summary "Rolled back to the state before the last update."
  exit 0
fi

# Which release.
[ "$resumed" = 1 ] || ui_info "Installed: $current"
curl -fsSL "$releases_url" -o "$tmp/releases.json" || fail "Could not read the release list." "Check your network access to $releases_url"
parse_releases <"$tmp/releases.json" >"$tmp/releases.tsv"
# Published releases with a plain x.y.z version, oldest first.
awk -F '\t' '$2 == 0 && $3 == 0 && $1 ~ /^[0-9]+\.[0-9]+\.[0-9]+$/ { print }' "$tmp/releases.tsv" |
  while IFS= read -r line; do printf '%s\t%s\n' "$(vnum "${line%%	*}")" "$line"; done | sort -n | cut -f2- >"$tmp/published.tsv"
[ -s "$tmp/published.tsv" ] || fail "The release list has no published release."

current_major=$(vmajor "$current")
latest_same=
latest_any=
while IFS= read -r line; do
  v=${line%%	*}
  latest_any=$v
  [ "$(vmajor "$v")" != "$current_major" ] || latest_same=$v
done <"$tmp/published.tsv"

if [ -n "$to" ]; then
  printf '%s' "$to" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$' || fail "'$to' is not a version like 1.2.3."
  cut -f1 "$tmp/published.tsv" | grep -qx "$to" || fail "There is no published release $to."
  target=$to
else
  target=$latest_same
  [ "$major" != 1 ] || target=$latest_any
fi

if [ -n "$target" ] && [ "$(vmajor "$target")" != "$current_major" ] && [ "$major" != 1 ]; then
  fail "$target has a higher major version than $current." "Major versions can change a lot. Read the changelog, then run: ./update.sh --to $target --major"
fi
if [ -n "$target" ] && [ "$(vnum "$target")" -lt "$(vnum "$current")" ]; then
  fail "$target is older than $current." "Updates only go forward (the database does not go back). Use --rollback to undo the last update."
fi
if [ -z "$target" ] || [ "$target" = "$current" ]; then
  ui_summary "Marshal $current is the newest release$([ "$major" = 1 ] || printf ' of major version %s' "$current_major"); nothing to do."
  if [ "$major" != 1 ] && [ -n "$latest_any" ] && [ "$(vmajor "$latest_any")" != "$current_major" ]; then
    ui_info "$latest_any is available and needs --major."
  fi
  exit 0
fi
[ "$resumed" = 1 ] || ui_info "Update: $current -> $target"
if [ "$resumed" != 1 ] && [ "$major" != 1 ] && [ "$(vnum "$latest_any")" -gt "$(vnum "$target")" ] && [ "$(vmajor "$latest_any")" != "$current_major" ]; then
  ui_info "$latest_any is available and needs --major."
fi

# The script of the target release does the update.
if [ "$resumed" != 1 ]; then
  curl -fsSL "$asset_base/v$target/update.sh" -o "$tmp/update.next.sh" || fail "Could not download update.sh of $target." "Check your network access to $asset_base"
  if ! cmp -s "$tmp/update.next.sh" "$self"; then
    ui_info "Continuing with the update.sh of $target."
    extra=
    [ "$major" != 1 ] || extra=--major
    [ "$assume_yes" != 1 ] || extra="$extra --yes"
    cp "$tmp/update.next.sh" "$tmp/update.sh"
    MARSHAL_UPDATE_TMP=$tmp
    export MARSHAL_UPDATE_TMP
    trap - EXIT
    # shellcheck disable=SC2086
    exec sh "$tmp/update.sh" --to "$target" $extra --resumed
  fi
fi

# What changed.
ui_gap
while IFS= read -r line; do
  v=${line%%	*}
  if [ "$(vnum "$v")" -gt "$(vnum "$current")" ] && [ "$(vnum "$v")" -le "$(vnum "$target")" ]; then
    ui_open "Marshal $v"
    body=$(printf '%s' "$line" | cut -f4-)
    [ -z "$body" ] || print_body "$body"
  fi
done <"$tmp/published.tsv"

ask_yes "Update Marshal from $current to $target?" y || { ui_summary "Nothing was changed."; exit 0; }

# From here on a failure restores the old state.
docker compose ps --status running --services 2>/dev/null | grep -qx marshal || fail "Marshal is not running." "Start it with: docker compose up -d. The backup runs inside the running container."

new_image=$image_repo:$target
if ! docker image inspect "$new_image" >/dev/null 2>&1; then
  run docker pull "$new_image" || fail "Could not pull $new_image." "Nothing was changed."
fi

stamp=$(date +%Y%m%d-%H%M%S)
backup_dir=backups/$stamp
ui_gap
ui_open "Backup"
ui_gutter "$(ui_paint gray "\$ docker compose exec -T marshal marshal backup --label pre-$target")"
if ! docker compose exec -T marshal marshal backup --label "pre-$target" >"$tmp/backup.out" 2>"$tmp/backup.err"; then
  while IFS= read -r line; do ui_gutter "$line"; done <"$tmp/backup.err"
  fail "The backup failed." "Nothing was changed. Marshal still runs $current."
fi
data_backup=$(tail -n 1 "$tmp/backup.out")
data_backup=${data_backup##*/}
[ -n "$data_backup" ] || fail "marshal backup printed no folder." "Nothing was changed."
ui_gutter "Data backup: /data/backups/$data_backup"
if ! { mkdir -p "$backup_dir" && cp -p compose.yaml "$backup_dir/compose.yaml" && cp -pR config "$backup_dir/config"; }; then
  rm -rf "$backup_dir"
  fail "Could not copy compose.yaml and config/ to $backup_dir." "Nothing was changed."
fi
ui_gutter "Files: $backup_dir"

touched=1

ui_gap
ui_open "Config"
config_touched=1
if ! run docker run --rm --user 0 -v "$PWD:/out" "$new_image" migrate-config --from "$current" --dir /out/config --host-uid "$(id -u)"; then
  rollback "The config migration failed."
fi

# Only the image tag changes: the new line is checked against the old file.
old_line=$(awk -v n="$image_line" 'NR == n' compose.yaml)
awk -v n="$image_line" -v old="$image_ref" -v new="$new_image" '
  NR == n { i = index($0, old); if (i) $0 = substr($0, 1, i - 1) new substr($0, i + length(old)) }
  { print }' compose.yaml >"$tmp/compose.new"
changed=$(diff compose.yaml "$tmp/compose.new" | grep -c '^>' || true)
[ "$changed" = 1 ] || rollback "Could not change the image tag in compose.yaml safely."
cat "$tmp/compose.new" >compose.yaml
ui_gutter "compose.yaml: $(printf '%s' "$old_line" | sed 's/^ *//') -> $(awk -v n="$image_line" 'NR == n { sub(/^ */, ""); print }' compose.yaml)"

ui_gap
ui_open "Restart"
run docker compose up -d || rollback "docker compose up failed."
ui_gutter "Waiting for /health (up to $health_timeout seconds)"
wait_healthy || rollback "Marshal $target did not become healthy in time."

# The script that ran is now the one of this release; keep it for next time.
if ! cmp -s "$self" update.sh 2>/dev/null; then
  cp "$self" update.sh.next && chmod +x update.sh.next && mv update.sh.next update.sh || true
fi

ui_gap
ui_info "Backups: /data/backups/$data_backup (data), $backup_dir (compose.yaml and config/)"
ui_summary "Marshal is now at $target."
