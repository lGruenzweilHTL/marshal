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
# backs up (marshal backup in the running container, plus compose.yaml, config/ and the proxy files into backups/<date>/),
# applies config changes in a one-shot container of the new image, changes the image tag, moves compose.yaml and config/ to the
# layout of the new release without questions (marshal init --upgrade: a 0.2.0 LAN install gets HTTPS of its own; an edited
# compose.yaml is never overwritten, the new one is written to compose.yaml.new), restarts and waits for GET /health. After that
# it tests the links, runs marshal check and prints what is not working yet: those are warnings, never a reason to roll back.
# When something fails before that it puts the old files back (compose.yaml, config/, the Caddyfile) and starts the old version
# again. Exit code: 0 when the update is done (also with warnings), 1 when it failed or was rolled back, 130 when interrupted.
#
# Needs: Docker with Compose, curl, and Marshal running (the backup runs inside it).
#
# For tests only (leave unset): MARSHAL_RELEASES_URL replaces the GitHub releases API URL (a file:// URL works),
# MARSHAL_ASSET_BASE replaces the base of the release downloads (<base>/v<version>/update.sh), and
# MARSHAL_HEALTH_TIMEOUT sets the seconds to wait for /health (default 180).
#
# The blocks copied from scripts/ set more variables than each of the two scripts reads.
# shellcheck disable=SC2034

# The release replaces the placeholder in the next line with the version; marshal init does the same when it copies this file.
MARSHAL_VERSION=__VERSION__

set -eu

releases_url=${MARSHAL_RELEASES_URL:-https://api.github.com/repos/lGruenzweilHTL/marshal/releases}
asset_base=${MARSHAL_ASSET_BASE:-https://github.com/lGruenzweilHTL/marshal/releases/download}
health_timeout=${MARSHAL_HEALTH_TIMEOUT:-180}
guide=https://lgruenzweilhtl.github.io/marshal/guides/backups-and-restore/
docs=https://lgruenzweilhtl.github.io/marshal/getting-started/requirements/
upgrade_result=.marshal-upgrade-result
# The files the layout step may write besides compose.yaml and config/: put back from the backup, or removed when the update made them.
layout_files="compose.yaml.new caddy/Caddyfile caddy/Caddyfile.new"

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
cleanup() {
  rm -f "$upgrade_result"
  rm -rf "$tmp"
}
trap cleanup EXIT

# 0 while nothing of the install was changed; 1 from the first change until the update succeeded.
touched=0
config_touched=0
update_since=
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

# The host facts: copied from scripts/hostfacts.sh (a test keeps the copies equal).
# --- hostfacts:begin
# ---- Host facts: only the host knows them, the wizard runs in a container. All of them answer nothing when unknown.

etc_dir=${MARSHAL_TEST_ETC:-/etc}
proc_dir=${MARSHAL_TEST_PROC:-/proc}

host_os() { uname -s 2>/dev/null || printf 'unknown'; }

# valid_ipv4 <text>: 0 for a.b.c.d with every part 0 to 255.
valid_ipv4() {
  [ -n "$1" ] || return 1
  printf '%s\n' "$1" | awk -F. 'NF == 4 { for (i = 1; i <= 4; i++) if ($i !~ /^[0-9]+$/ || $i > 255) exit 1; exit 0 } { exit 1 }'
}

# ip_in_cidr <address> <a.b.c.d/n>
ip_in_cidr() {
  awk -v ip="$1" -v cidr="$2" '
    function num(a,  p) { split(a, p, "."); return ((p[1] * 256 + p[2]) * 256 + p[3]) * 256 + p[4] }
    BEGIN { split(cidr, c, "/"); size = 2 ^ (32 - c[2]); start = int(num(c[1]) / size) * size; n = num(ip); exit !(n >= start && n < start + size) }'
}

# cidr_overlap <a.b.c.d/n> <a.b.c.d/n>: 0 when the two networks share an address.
cidr_overlap() {
  awk -v a="$1" -v b="$2" '
    function num(x,  p) { split(x, p, "."); return ((p[1] * 256 + p[2]) * 256 + p[3]) * 256 + p[4] }
    function first(c,  q, s) { split(c, q, "/"); s = 2 ^ (32 - q[2]); return int(num(q[1]) / s) * s }
    function size(c,  q) { split(c, q, "/"); return 2 ^ (32 - q[2]) }
    BEGIN { exit !(first(a) < first(b) + size(b) && first(b) < first(a) + size(a)) }'
}

# The IPv4 subnets of the Docker bridge networks, one per line.
docker_subnets() {
  for net in $(docker network ls --filter driver=bridge --format '{{.Name}}' 2>/dev/null || true); do
    for subnet in $(docker network inspect -f '{{range .IPAM.Config}}{{.Subnet}} {{end}}' "$net" 2>/dev/null || true); do
      case $subnet in *:* | '') ;; *) printf '%s\n' "$subnet" ;; esac
    done
  done
}

# The LAN address: the source address of the route to the internet (nothing is sent), else the first address outside the Docker networks.
host_address() {
  addr=
  case $(host_os) in
    Darwin)
      iface=$(route -n get default 2>/dev/null | awk '/interface:/ { print $2; exit }') || iface=
      [ -z "$iface" ] || addr=$(ipconfig getifaddr "$iface" 2>/dev/null) || addr=
      ;;
    *)
      addr=$(ip -4 route get 1.1.1.1 2>/dev/null | awk '{ for (i = 1; i < NF; i++) if ($i == "src") { print $(i + 1); exit } }') || addr=
      ;;
  esac
  if ! valid_ipv4 "$addr"; then
    addr=
    subnets=$(docker_subnets)
    for candidate in $(hostname -I 2>/dev/null || true); do
      valid_ipv4 "$candidate" || continue
      inside=0
      for subnet in $subnets 172.17.0.0/16; do
        if ip_in_cidr "$candidate" "$subnet"; then inside=1; break; fi
      done
      [ "$inside" = 1 ] || { addr=$candidate; break; }
    done
  fi
  [ -z "$addr" ] || printf '%s\n' "$addr"
}

host_name() {
  name=$(hostname -s 2>/dev/null || hostname 2>/dev/null || true)
  printf '%s\n' "$name"
}

# The IANA time zone of the host; only a plausible name is passed on.
host_timezone() {
  tz=
  case ${TZ:-} in */*) tz=${TZ#:} ;; esac
  [ -n "$tz" ] || tz=$(timedatectl show -p Timezone --value 2>/dev/null) || tz=
  if [ -z "$tz" ] && [ -r "$etc_dir/timezone" ]; then tz=$(head -n 1 "$etc_dir/timezone"); fi
  if [ -z "$tz" ]; then
    link=$(readlink "$etc_dir/localtime" 2>/dev/null) || link=
    case $link in */zoneinfo/*) tz=${link#*/zoneinfo/} ;; esac
  fi
  case $tz in
    '' | *[!A-Za-z0-9_+/-]*) ;;
    *) printf '%s\n' "$tz" ;;
  esac
}

# yes when Docker has the NVIDIA runtime, else no.
host_gpu() {
  runtimes=$(docker info --format '{{range $name, $runtime := .Runtimes}}{{$name}} {{end}}' 2>/dev/null) || runtimes=
  case " $runtimes" in *" nvidia "*) printf 'yes\n' ;; *) printf 'no\n' ;; esac
}

# host_free_disk_gb <install folder>: whole GB free where Docker keeps its data (the models go there), else in the install folder.
host_free_disk_gb() {
  docker_root=$(docker info --format '{{.DockerRootDir}}' 2>/dev/null) || docker_root=
  for path in "$docker_root" "$1"; do
    [ -n "$path" ] && [ -d "$path" ] || continue
    kb=$(df -Pk "$path" 2>/dev/null | awk 'NR == 2 { print $4 }') || kb=
    case $kb in '' | *[!0-9]*) continue ;; esac
    printf '%s\n' "$((kb / 1048576))"
    return 0
  done
  return 0
}

host_memory_gb() {
  if [ -r "$proc_dir/meminfo" ]; then
    kb=$(awk '/^MemTotal:/ { print $2; exit }' "$proc_dir/meminfo")
    case $kb in '' | *[!0-9]*) return 0 ;; esac
    printf '%s\n' "$(((kb + 524288) / 1048576))"
  else
    bytes=$(sysctl -n hw.memsize 2>/dev/null) || bytes=
    case $bytes in '' | *[!0-9]*) return 0 ;; esac
    printf '%s\n' "$(((bytes + 536870912) / 1073741824))"
  fi
}

# TCP ports something on the host listens on: sorted, without duplicates, separated by commas.
host_used_ports() {
  if command -v ss >/dev/null 2>&1; then
    ports=$(ss -ltn 2>/dev/null | awk 'NR > 1 { n = split($4, a, ":"); print a[n] }')
  elif command -v lsof >/dev/null 2>&1; then
    ports=$(lsof -nP -iTCP -sTCP:LISTEN 2>/dev/null | awk 'NR > 1 { n = split($9, a, ":"); print a[n] }')
  elif command -v netstat >/dev/null 2>&1; then
    ports=$(netstat -an 2>/dev/null | awk '/LISTEN/ { n = split($4, a, /[.:]/); print a[n] }')
  else
    return 0
  fi
  printf '%s\n' "$ports" | grep -E '^[0-9]+$' | sort -un | paste -sd, - || true
}

# The Docker bridge networks as name=subnet,name=subnet: a reverse proxy in a container is found by its network.
host_networks() {
  out=
  for net in $(docker network ls --filter driver=bridge --format '{{.Name}}' 2>/dev/null || true); do
    case $net in *,* | *=*) continue ;; esac
    for subnet in $(docker network inspect -f '{{range .IPAM.Config}}{{.Subnet}} {{end}}' "$net" 2>/dev/null || true); do
      case $subnet in *:* | '') ;; *) out="$out${out:+,}$net=$subnet"; break ;; esac
    done
  done
  [ -z "$out" ] || printf '%s\n' "$out"
}

# The networks the host reaches through routes (VPNs, other LANs).
host_routes() {
  case $(host_os) in
    Darwin) netstat -rn -f inet 2>/dev/null | awk '$1 ~ /^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+\/[0-9]+$/ { print $1 }' ;;
    *) ip -4 route show 2>/dev/null | awk '$1 ~ /^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+\/[0-9]+$/ { print $1 }' ;;
  esac
}

# A /24 for Marshal's own Docker network (a fixed list: the first that no Docker network and no route uses); nothing when all are taken.
free_subnet() {
  used=$(
    docker_subnets
    host_routes
  )
  for n in 77 78 79 80 81 82 83 84 85 86; do
    candidate=172.29.$n.0/24
    taken=0
    for other in $used; do
      if cidr_overlap "$candidate" "$other"; then taken=1; break; fi
    done
    [ "$taken" = 1 ] || { printf '%s\n' "$candidate"; return 0; }
  done
  return 0
}

facts_address=
facts_name=
facts_timezone=
facts_gpu=
facts_disk=
facts_memory=
facts_ports=
facts_networks=
facts_subnet=

collect_host_facts() {
  facts_address=$(host_address)
  facts_name=$(host_name)
  facts_timezone=$(host_timezone)
  facts_gpu=$(host_gpu)
  facts_disk=$(host_free_disk_gb "$1")
  facts_memory=$(host_memory_gb)
  facts_ports=$(host_used_ports)
  facts_networks=$(host_networks)
  facts_subnet=$(free_subnet)
}
# --- hostfacts:end

# The checks after the start: copied from scripts/checks.sh (a test keeps the copies equal).
# --- checks:begin
open_problems=
problem_count=0

# add_problem <what is wrong> <how to fix it>: remembered for the ending, which then says "open problems" and exits with 2.
add_problem() {
  problem_count=$((problem_count + 1))
  open_problems="$open_problems$1	$2
"
}

# probe_link <url>: 0 when <url>api/v1/auth/antiforgery answers 200 with a trusted certificate, 2 when it answers only when the
# certificate is not checked, 1 when nothing answers, 3 when there is no tool to ask with.
probe_link() {
  probe_target=${1}api/v1/auth/antiforgery
  if command -v curl >/dev/null 2>&1; then
    code=$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 "$probe_target" 2>/dev/null) || code=000
    [ "$code" != 200 ] || return 0
    code=$(curl -sk -o /dev/null -w '%{http_code}' --max-time 10 "$probe_target" 2>/dev/null) || code=000
    [ "$code" = 200 ] && return 2
    return 1
  elif command -v wget >/dev/null 2>&1; then
    wget -q -O /dev/null -T 10 "$probe_target" 2>/dev/null && return 0
    wget -q -O /dev/null -T 10 --no-check-certificate "$probe_target" 2>/dev/null && return 2
    return 1
  fi
  return 3
}

setup_code=
account_exists=no

# The setup code: the code alone on line 2 of the output; no line 2 when the account exists already.
fetch_setup_code() {
  out=$(docker compose exec -T marshal marshal setup-code 2>/dev/null </dev/null) || out=
  case $out in
    "Setup code"*) setup_code=$(printf '%s\n' "$out" | sed -n '2p') ;;
    *"already exists"*) account_exists=yes ;;
  esac
  [ -n "$setup_code" ] || [ "$account_exists" = yes ] || add_problem "No setup code could be created." "docker compose exec marshal marshal setup-code"
}

# Tests every link of the wizard's result; the ones that answer are offered in the ending.
tested_links=
test_links() {
  ui_gap
  ui_open "Links"
  tries=5
  [ "$r_reach" = lan ] || tries=20
  while IFS= read -r link; do
    [ -n "$link" ] || continue
    attempt=0
    while :; do
      status=0
      probe_link "$link" || status=$?
      [ "$status" = 1 ] || break
      attempt=$((attempt + 1))
      [ "$attempt" -lt "$tries" ] || break
      sleep 3
    done
    case $status in
      0 | 3)
        if [ "$status" = 0 ]; then ui_gutter "$link answers."; else ui_gutter "$link was not tested: neither curl nor wget is installed."; fi
        tested_links="$tested_links$link
"
        ;;
      2)
        if [ "$r_reach" = lan ]; then ui_gutter "$link answers (with Marshal's own certificate)."; else ui_gutter "$link answers, but its certificate is not trusted."; fi
        tested_links="$tested_links$link
"
        if [ "$r_reach" != lan ]; then
          add_problem "$link answers, but its certificate is not trusted (the proxy may still be getting one)." "Wait a minute and open it again; with the bundled proxy, docker compose logs caddy shows the progress."
        fi
        ;;
      *)
        ui_warn "$link does not answer."
        add_problem "$link does not answer." "Look at: docker compose logs marshal, and at the address, the port and the proxy ($docs)"
        ;;
    esac
  done <<EOF
$r_links
EOF
  # A name that only the browsers resolve (split DNS, no hairpin) must still reach the person, with the code.
  if [ -z "$tested_links" ]; then
    ui_warn "None of the links answered from this machine; they are listed anyway."
    tested_links=$r_links
  fi
}

# Runs `marshal check` in the container and files every failed line as a problem.
run_check() {
  ui_gap
  ui_open "Check"
  ui_gutter "$(ui_paint gray "\$ docker compose exec -T marshal marshal check")"
  attempt=1
  while :; do
    status=0
    docker compose exec -T marshal marshal check >"$tmp/check.out" 2>"$tmp/check.err" </dev/null || status=$?
    if [ "$status" = 2 ] && [ "$attempt" = 1 ]; then
      # A model that is still loading needs a moment.
      ui_gutter "$(ui_paint gray "Something did not answer yet; trying once more in 15 seconds.")"
      sleep 15
      attempt=2
      continue
    fi
    break
  done
  while IFS= read -r line; do
    case $line in
      '[FAIL]'*)
        message=${line#\[FAIL\] }
        ui_warn "$message"
        # The check names its own fix at the end of the line.
        case $message in
          *" Fix: "*) add_problem "${message%% Fix: *}" "${message#* Fix: }" ;;
          *) add_problem "$message" "Then run: docker compose exec marshal marshal check" ;;
        esac
        ;;
      '') ;;
      *) ui_gutter "$line" ;;
    esac
  done <"$tmp/check.out"
  if [ "$status" != 0 ] && [ "$status" != 2 ]; then
    while IFS= read -r line; do ui_gutter "$line"; done <"$tmp/check.err"
    add_problem "marshal check did not run (exit code $status)." "docker compose exec marshal marshal check"
  fi
}

# The result of the setup or the upgrade (key=value lines, no secrets): what the start and the ending need.
r_changed=yes
r_reach=
r_http=8080
r_token_url=
r_links=
r_models=
r_todo=
r_layout=
r_https=

read_result() {
  [ -f "$1" ] || return 1
  r_changed=yes
  r_reach=''
  r_http=8080
  r_token_url=''
  r_links=''
  r_models=''
  r_todo=''
  r_layout=''
  r_https=''
  while IFS= read -r line || [ -n "$line" ]; do
    key=${line%%=*}
    value=${line#*=}
    case $key in
      changed) r_changed=$value ;;
      reach) r_reach=$value ;;
      http_port) r_http=$value ;;
      token_url) r_token_url=$value ;;
      link) r_links="$r_links$value
" ;;
      ollama_model) r_models="$r_models$value
" ;;
      todo) r_todo="$r_todo$value
" ;;
      layout) r_layout=$value ;;
      https) r_https=$value ;;
    esac
  done <"$1"
  return 0
}
# --- checks:end

print_database_steps() {
  ui_warn "The new version may already have changed the database. If the old version does not run cleanly, restore the database from the backup made before the update:"
  ui_gutter "docker compose stop marshal"
  ui_gutter "docker compose run --rm --no-deps --user 0 --entrypoint sh marshal -c 'rm -rf /data/marshal.db /data/marshal.db-wal /data/marshal.db-shm /data/keys && cp /data/backups/$1/marshal.db /data/marshal.db && cp -r /data/backups/$1/keys /data/keys && chown -R app:app /data/marshal.db /data/keys'"
  ui_gutter "docker compose up -d"
  ui_info "The backup folders are listed by: docker compose exec marshal ls /data/backups"
  ui_info "Details: $guide"
}

# save_layout_files: the files the layout step may write, copied to the backup when they exist. The marker says that this backup
# knows them, so that a file missing from it is a file the update made.
save_layout_files() {
  : >"$backup_dir/.layout-files-saved" || return 1
  [ ! -f compose.yaml.new ] || cp -p compose.yaml.new "$backup_dir/compose.yaml.new" || return 1
  [ ! -d caddy ] || cp -pR caddy "$backup_dir/caddy" || return 1
}

# Puts compose.yaml (and config/ when it was changed) back from backups/<stamp>/, with the proxy files of the layout step: what the
# backup holds is put back, what the update made is removed, and what was never named stays (your own files).
restore_files() {
  [ -f "$backup_dir/compose.yaml" ] || return 1
  # The content is copied into the file that is there, so its owner and mode stay.
  cat "$backup_dir/compose.yaml" >compose.yaml
  if [ "$config_touched" = 1 ] && [ -d "$backup_dir/config" ]; then
    # In place: the running container has config/ mounted, and a new folder would leave it looking at the old one.
    for entry in config/* config/.[!.]*; do
      [ -e "$entry" ] || [ -L "$entry" ] || continue
      rm -rf "$entry"
    done
    cp -pR "$backup_dir/config/." config/
  fi
  for entry in $layout_files; do
    if [ -f "$backup_dir/$entry" ]; then
      mkdir -p "$(dirname "$entry")"
      cat "$backup_dir/$entry" >"$entry"
    elif [ -f "$backup_dir/.layout-files-saved" ] && [ -f "$entry" ]; then
      rm -f "$entry"
    fi
  done
  if [ -f "$backup_dir/.layout-files-saved" ] && [ ! -d "$backup_dir/caddy" ]; then
    rmdir caddy 2>/dev/null || true
  fi
}

rollback() {
  reason=$1
  ui_error "$reason"
  if [ "$touched" != 1 ]; then
    ui_summary "Nothing was changed."
    exit 1
  fi
  # Only what the new version logged counts: the old container's own start logged its migrations long ago. When the log cannot be read, assume the worst.
  migrated=0
  if docker compose logs --no-color --since "$update_since" marshal >"$tmp/rollback.logs" 2>&1; then
    ! grep -q 'Applied [0-9][0-9]* pending database migrations' "$tmp/rollback.logs" || migrated=1
  else
    migrated=1
  fi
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
    --help | -h) sed -n '2,18p' "$0" 2>/dev/null | sed 's/^# \{0,1\}//'; exit 0 ;;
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
  # The installer saves files here too when it changes settings: only a copy with another version is from before an update.
  for saved in backups/*/; do
    [ -f "$saved/compose.yaml" ] || continue
    ! grep -qF "$image_repo:$current" "$saved/compose.yaml" || continue
    last=${saved#backups/}
    last=${last%/}
  done
  [ -n "$last" ] || fail "backups/ has no saved compose.yaml from before an update."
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
if ! { mkdir -p "$backup_dir" && cp -p compose.yaml "$backup_dir/compose.yaml" && cp -pR config "$backup_dir/config" && save_layout_files; }; then
  rm -rf "$backup_dir"
  fail "Could not copy compose.yaml, config/ and the proxy files to $backup_dir." "Nothing was changed."
fi
ui_gutter "Files: $backup_dir"

touched=1
update_since=$(date -u +%Y-%m-%dT%H:%M:%SZ)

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

# The layout of the new release. It runs after the image line is changed, so the install already names the version that runs init.
ui_gap
ui_open "Layout"
collect_host_facts "$PWD"
set -- --upgrade --out /out --host-uid "$(id -u)" --host-gid "$(id -g)" --result "/out/$upgrade_result"
[ -z "$facts_address" ] || set -- "$@" --host-address "$facts_address"
[ -z "$facts_name" ] || set -- "$@" --host-name "$facts_name"
[ -z "$facts_ports" ] || set -- "$@" --used-ports "$facts_ports"
layout_status=0
rm -f "$upgrade_result"
run docker run --rm --user 0 -v "$PWD:/out" "$new_image" init "$@" || layout_status=$?
case $layout_status in
  0 | 3) ;;
  *) rollback "Moving compose.yaml to the layout of $target failed." ;;
esac
read_result "$upgrade_result" || rollback "The layout step of $target wrote no result."
rm -f "$upgrade_result"
case $r_https in
  edited)
    add_problem "Your compose.yaml was edited, so it keeps its content and Marshal's own HTTPS is not set up." "Merge compose.yaml.new into compose.yaml (diff compose.yaml compose.yaml.new), set the keys named above in config/marshal.yaml, then run: docker compose up -d"
    ;;
  port)
    add_problem "Port 8443 is in use on this host, so Marshal's own HTTPS is not set up (logins need HTTPS)." "Free the port, then run the installer of $target in this folder: curl -fsSL $asset_base/v$target/install.sh | sh -s -- --dir $PWD (it asks for another port if you like)"
    ;;
esac
if [ "$r_layout" = edited ] && [ "$r_https" != edited ]; then
  add_problem "Your compose.yaml was edited, so it keeps its content; the layout of $target is in compose.yaml.new." "Merge it (diff compose.yaml compose.yaml.new), then run: docker compose up -d"
fi

ui_gap
ui_open "Restart"
run docker compose up -d || rollback "docker compose up failed."
ui_gutter "Waiting for /health (up to $health_timeout seconds)"
wait_healthy || rollback "Marshal $target did not become healthy in time."

# The script that ran is now the one of this release; keep it for next time.
if ! cmp -s "$self" update.sh 2>/dev/null; then
  cp "$self" update.sh.next && chmod +x update.sh.next && mv update.sh.next update.sh || true
fi

# Marshal is healthy: what follows is information. A failure here is a warning with its fix, never a rollback.
test_links
run_check
fetch_setup_code

ui_gap
if [ "$problem_count" -eq 0 ]; then ui_open "Marshal $target is running"; else ui_open "Marshal $target is running, with open problems"; fi
if [ -n "$tested_links" ]; then
  if [ -n "$setup_code" ]; then
    ui_gutter "Open one of these and create the admin account:"
  elif [ "$account_exists" = yes ]; then
    ui_gutter "The admin account exists already. Open:"
  else
    ui_gutter "Open:"
  fi
  while IFS= read -r link; do
    [ -n "$link" ] || continue
    if [ -n "$setup_code" ]; then ui_gutter "  ${link}setup#code=$setup_code"; else ui_gutter "  $link"; fi
  done <<EOF
$tested_links
EOF
fi
[ -z "$setup_code" ] || ui_gutter "Setup code: $setup_code (works once; a new one: docker compose exec marshal marshal setup-code)"
if [ "$r_reach" = lan ] && [ "$r_https" = on ]; then
  ui_muted "Your browser warns about the certificate once per device: Marshal made it itself. Accept it, or install the root certificate: docker compose exec -T marshal marshal tls export"
fi
if [ -n "$r_token_url" ]; then
  ui_gutter "Home Assistant and other clients with a token keep using $r_token_url (plain HTTP)."
fi
if [ "$problem_count" -gt 0 ]; then
  ui_gap
  ui_open "Open problems"
  while IFS="	" read -r what fix; do
    [ -n "$what" ] || continue
    ui_warn "$what"
    [ -z "$fix" ] || ui_gutter "  Fix: $fix"
  done <<EOF
$open_problems
EOF
fi

ui_gap
ui_info "Backups: /data/backups/$data_backup (data), $backup_dir (compose.yaml, config/ and the proxy files)"
if [ "$problem_count" -eq 0 ]; then
  ui_summary "Marshal is now at $target."
else
  ui_summary "Marshal is now at $target, with $problem_count open problem$([ "$problem_count" -eq 1 ] || printf s)."
fi
