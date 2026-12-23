#!/bin/sh
# Marshal installer: checks Docker, runs the setup wizard (`marshal init`) of the released image in a one-shot container and,
# when you agree, starts Marshal, downloads the models, waits until it is healthy, tests every link and prints one ending with
# real addresses, the setup code and a token for Home Assistant. Everything it runs is printed first.
#
#   curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/latest/download/install.sh | sh
#   sh install.sh [--dir <folder>] [--version <x.y.z>] [--allow-root] [--yes] [--start | --no-start]
#                 [--secrets <folder>] [-- <marshal init options>]
#
#   --dir <folder>      install folder (default: ask, suggesting ./marshal)
#   --version <v>       image version to install (default: the version of this script, `latest` in a checkout)
#   --allow-root        run as root (refused by default: the files would belong to root)
#   --yes               do not ask for the folder (use ./marshal); the wizard still asks, unless
#                       `-- --non-interactive ...` is given: everything after `--` goes to `marshal init`
#   --start             start Marshal at the end without asking
#   --no-start          do not start it and do not ask
#   --secrets <folder>  secret files (one per secret, named like `ha_token`) for `-- --non-interactive`; the folder is
#                       mounted read-only into the wizard and never changed
#
# Without a terminal the script asks nothing and starts Marshal, unless --no-start is given.
# Exit code: 0 everything works, 2 Marshal runs with open problems (listed at the end), 1 it does not run or the setup failed,
# 130 cancelled.
#
# Needs Docker with the Compose plugin. Questions are read from the terminal, so `curl | sh` works. Running it again in the
# folder of an install changes settings (and finishes what an earlier run left open, such as a model download).
#
# For tests only (leave unset): MARSHAL_HEALTH_TIMEOUT sets the seconds to wait for /health (default 180), MARSHAL_TTY replaces
# /dev/tty, MARSHAL_TEST_ETC and MARSHAL_TEST_PROC replace /etc and /proc for the host facts, and MARSHAL_INSTALL_LIB=1 only
# defines the functions.
# The blocks copied from scripts/ set more variables than each of the two scripts reads.
# shellcheck disable=SC2034

# The release replaces the placeholder in the next line with the version; the repository keeps the placeholder.
MARSHAL_VERSION=__VERSION__

set -eu

image=ghcr.io/lgruenzweilhtl/marshal
docs=https://lgruenzweilhtl.github.io/marshal/getting-started/requirements/
ha_docs=https://lgruenzweilhtl.github.io/marshal/getting-started/connect-home-assistant/
backup_docs=https://lgruenzweilhtl.github.io/marshal/guides/backups-and-restore/
health_timeout=${MARSHAL_HEALTH_TIMEOUT:-180}
tty_device=${MARSHAL_TTY:-/dev/tty}
result_name=.marshal-install-result
# Exists while written settings were not applied to a running Marshal yet, so a run that was interrupted is finished by the next.
pending_name=.marshal-apply-pending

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

# The health wait: copied from scripts/health.sh (a test keeps the copies equal).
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

# What a Ctrl+C or a failure may truthfully say depends on how far the installer got.
phase=prepare
dir=
tmp=

cleanup() {
  [ -z "$dir" ] || rm -f "$dir/$result_name"
  [ -z "$tmp" ] || rm -rf "$tmp"
}
trap cleanup EXIT

on_signal() {
  trap '' INT TERM
  ui_gap
  ui_warn "Interrupted."
  case $phase in
    prepare) ui_summary "Nothing was changed." ;;
    wizard) ui_summary "Cancelled during the setup. Files that were already written stay; run the installer again to continue." ;;
    written) ui_summary "Cancelled before Marshal was started. The files are written; run the installer again to start it." ;;
    pulling) ui_summary "Cancelled while downloading images. The files are written and nothing was started; run the installer again: it downloads what is missing." ;;
    *) ui_summary "Cancelled before it finished: Marshal may be only partly started and nothing was checked. Run the installer again; it continues where it stopped." ;;
  esac
  exit 130
}
trap on_signal INT TERM

fail() {
  ui_error "$1"
  [ $# -lt 2 ] || ui_info "$2"
  case $phase in
    prepare) ui_summary "Nothing was installed." ;;
    *) ui_summary "The installation did not finish." ;;
  esac
  exit 1
}

# Questions come from the terminal, even when the script itself is piped into sh.
have_tty() { ( : <"$tty_device" ) 2>/dev/null; }

# ask_yes <question> <default y|n>: the answer is 0 for yes; without a terminal the answer is the default.
ask_yes() {
  default=$2
  have_tty || { [ "$default" = y ]; return; }
  ui_gap
  ui_open "$1"
  while :; do
    if [ "$default" = y ]; then ui_prompt "y/n [Y/n]: "; else ui_prompt "y/n [y/N]: "; fi
    IFS= read -r reply <"$tty_device" || reply=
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

# The checks of the start and the ending: copied from scripts/checks.sh (a test keeps the copies equal).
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

# ---- The wizard

# secrets_args <folder>: --secret name=@/secrets-in/name for every file of the folder, one argument per line (paths only, never a value).
secrets_args() {
  for file in "$1"/*; do
    [ -f "$file" ] || continue
    name=${file##*/}
    printf '%s\n%s\n' "--secret" "$name=@/secrets-in/$name"
  done
}

# run_wizard <marshal init options of the person ...>: the one-shot container with the host facts. Sets wizard_status.
wizard_status=0
run_wizard() {
  # The host facts come before the person's options: when both name an option, the later one wins.
  [ -z "$facts_subnet" ] || set -- --network-subnet "$facts_subnet" "$@"
  [ -z "$facts_networks" ] || set -- --networks "$facts_networks" "$@"
  [ -z "$facts_ports" ] || set -- --used-ports "$facts_ports" "$@"
  [ -z "$facts_memory" ] || set -- --memory "$facts_memory" "$@"
  [ -z "$facts_disk" ] || set -- --free-disk "$facts_disk" "$@"
  [ -z "$facts_gpu" ] || set -- --gpu "$facts_gpu" "$@"
  [ -z "$facts_timezone" ] || set -- --host-timezone "$facts_timezone" "$@"
  [ -z "$facts_name" ] || set -- --host-name "$facts_name" "$@"
  [ -z "$facts_address" ] || set -- --host-address "$facts_address" "$@"
  set -- "$image:$version" init --out /out --host-uid "$(id -u)" --host-gid "$(id -g)" --from-installer --result "/out/$result_name" "$@"
  if [ -n "$secrets_dir" ]; then
    while IFS= read -r line; do
      [ -z "$line" ] || set -- "$@" "$line"
    done <<EOF
$(secrets_args "$secrets_dir")
EOF
    set -- -v "$secrets_dir:/secrets-in:ro" "$@"
  fi
  # The wizard draws its own colours: it needs the terminal settings of the host (a variable that is not set stays unset).
  set -- --rm --user 0 -e NO_COLOR -e COLORTERM -e TERM --add-host host.docker.internal:host-gateway -v "$dir:/out" "$@"
  wizard_status=0
  if [ "$interactive" = -it ]; then
    run docker run -it "$@" <"$tty_device" || wizard_status=$?
  else
    # Standard input stays closed: with `curl | sh` it is the script itself.
    run docker run -i "$@" </dev/null || wizard_status=$?
  fi
}

# ---- Start


# show_not_running <what happened>: the state, the log and the next step; the installer ends here.
show_not_running() {
  ui_gap
  ui_open "Marshal is not running"
  ui_error "$1"
  docker compose ps -a 2>&1 | while IFS= read -r line; do ui_gutter "$line"; done
  ui_gutter "$(ui_paint gray "\$ docker compose logs --no-color --tail 40 marshal")"
  docker compose logs --no-color --tail 40 marshal 2>&1 | while IFS= read -r line; do ui_gutter "$line"; done
  ui_info "Fix the cause (the log names it; the settings are in $dir/config/marshal.yaml), then run this installer again: it continues from here."
  ui_summary "Marshal is not running."
  exit 1
}

# Compose names a project after its folder: a second folder of the same name would replace the containers of the first.
refuse_foreign_project() {
  project=$(docker compose config 2>/dev/null </dev/null | sed -n 's/^name: //p' | head -n 1) || project=
  [ -n "$project" ] || return 0
  here=$(pwd -P)
  docker ps -a --filter "label=com.docker.compose.project=$project" --format '{{.Label "com.docker.compose.project.working_dir"}}' 2>/dev/null </dev/null >"$tmp/projects" || return 0
  while IFS= read -r other; do
    [ -n "$other" ] || continue
    there=$(cd "$other" 2>/dev/null && pwd -P) || there=$other
    [ "$there" = "$here" ] || fail "The Compose project \"$project\" already runs from $other, so nothing was started." "Install into a folder with another name: Compose names the project after the folder."
  done <"$tmp/projects"
}

# Downloads the images that are not here yet, with docker's own progress.
pull_images() {
  for ref in $(docker compose config --images 2>/dev/null); do
    docker image inspect "$ref" >/dev/null 2>&1 && continue
    run docker pull "$ref" || fail "Could not download $ref." "Check the network and run the installer again; nothing is lost."
  done
}

# Starts Ollama first and downloads every model that is not there. A failed download is an open problem, not a success.
pull_models() {
  [ -n "$r_models" ] || return 0
  ui_gap
  ui_open "Models"
  run docker compose up -d ollama || fail "Ollama did not start." "Look at: docker compose logs ollama"
  waited=0
  until docker compose exec -T ollama ollama list >/dev/null 2>&1; do
    [ "$waited" -lt 60 ] || fail "Ollama did not answer within 60 seconds." "Look at: docker compose logs ollama"
    sleep 2
    waited=$((waited + 2))
  done
  while IFS= read -r model; do
    [ -n "$model" ] || continue
    if docker compose exec -T ollama ollama list 2>/dev/null </dev/null | awk -v m="$model" 'NR > 1 && ($1 == m || $1 == m ":latest") { found = 1 } END { exit !found }'; then
      ui_gutter "$model is already downloaded."
      continue
    fi
    ui_gutter "$(ui_paint gray "\$ docker compose exec ollama ollama pull $model")"
    pulled=yes
    if have_tty && [ -t 1 ]; then
      docker compose exec ollama ollama pull "$model" <"$tty_device" || pulled=no
    else
      # No terminal: ollama's progress bar would fill the log with control codes, so only the end is shown.
      ui_gutter "Downloading $model (this can take a while)"
      docker compose exec -T ollama ollama pull "$model" >"$tmp/pull.out" 2>&1 </dev/null || pulled=no
      if [ "$pulled" = no ]; then
        tail -c 400 "$tmp/pull.out" | tr '\033\r' '\n' | grep -v '^\[' | tail -n 3 | while IFS= read -r line; do ui_gutter "$line"; done
      fi
    fi
    if [ "$pulled" = no ]; then
      ui_warn "The download of $model failed."
      add_problem "The model $model was not downloaded, so replies or memory will fail until it is." "docker compose exec ollama ollama pull $model (or run this installer again: it only downloads what is missing)"
    fi
  done <<EOF
$r_models
EOF
}


ha_token=
ha_token_note=


# The token Home Assistant calls Marshal with; an existing one is never replaced.
fetch_ha_token() {
  listed=$(docker compose exec -T marshal marshal tokens list 2>/dev/null </dev/null) || listed=
  if printf '%s\n' "$listed" | grep '  home-assistant  ' | grep -qv ' revoked$'; then
    ha_token_note="A token named home-assistant exists already and was kept. A new one: docker compose exec marshal marshal tokens create --name home-assistant-2 --scope home-assistant"
    return 0
  fi
  out=$(docker compose exec -T marshal marshal tokens create --name home-assistant --scope home-assistant 2>/dev/null </dev/null) || out=
  ha_token=$(printf '%s\n' "$out" | sed -n '2p')
  [ -n "$ha_token" ] || add_problem "The token for Home Assistant could not be created." "docker compose exec marshal marshal tokens create --name home-assistant --scope home-assistant"
}


# start_marshal: pull, models, start, wait, links, check, code, token. Ends the script itself when Marshal does not run.
start_marshal() {
  phase=start
  cd "$dir"
  ui_gap
  ui_open "Start"
  refuse_foreign_project
  phase=pulling
  pull_images
  phase=start
  existed=no
  [ -z "$(marshal_container_state)" ] || existed=yes
  running=$(docker compose ps --status running --services 2>/dev/null </dev/null) || running=
  pull_models
  # A service that is no longer in compose.yaml (Caddy after leaving a domain) must not keep its ports.
  run docker compose up -d --remove-orphans || show_not_running "docker compose up failed."
  # Marshal and Caddy read their configuration only at their start. A Marshal that kept crashing waits between its attempts,
  # so it is started again with the configuration as it is now.
  if [ "$existed" = yes ] && { [ -f "$dir/$pending_name" ] || ! health_ok; }; then
    run docker compose restart marshal || show_not_running "Marshal did not restart."
  fi
  if [ -f "$dir/$pending_name" ] && printf '%s\n' "$running" | grep -qx caddy && docker compose ps --services 2>/dev/null </dev/null | grep -qx caddy; then
    run docker compose restart caddy || add_problem "Caddy did not restart, so it may still serve the old domain." "docker compose restart caddy"
  fi
  ui_gutter "Waiting for Marshal to become healthy (up to $health_timeout seconds)"
  status=0
  wait_healthy || status=$?
  case $status in
    0) ;;
    2) show_not_running "The marshal container stopped or keeps restarting." ;;
    *) show_not_running "Marshal did not become healthy within $health_timeout seconds." ;;
  esac
  ui_gutter "Marshal is healthy."
  rm -f "$dir/$pending_name"

  test_links
  run_check
  fetch_setup_code
  fetch_ha_token
}

# ---- The ending

print_ending() {
  ui_gap
  if [ "$problem_count" -eq 0 ]; then ui_open "Marshal is running"; else ui_open "Marshal is running, with open problems"; fi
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
  [ -z "$setup_code" ] || ui_gutter "Setup code: $setup_code (works once; a new one: docker compose exec marshal marshal setup-code)"
  if [ "$r_reach" = lan ]; then
    ui_muted "Your browser warns about the certificate once per device: Marshal made it itself. Accept it, or install the root certificate: docker compose exec -T marshal marshal tls export"
  fi

  token_base=$r_token_url
  [ -n "$token_base" ] || [ -z "$facts_address" ] || token_base=http://$facts_address:$r_http
  [ -n "$token_base" ] || token_base="http://<this host>:$r_http"
  ui_gap
  ui_open "Home Assistant"
  if [ -n "$ha_token" ]; then
    ui_gutter "Token (shown once, copy it now): $ha_token"
    ui_gutter "Address: $token_base (plain HTTP, only for Home Assistant and other clients with a token)"
    ui_gutter "In Home Assistant: add the Marshal integration, enter that address and token. Steps: $ha_docs"
  elif [ -n "$ha_token_note" ]; then
    ui_gutter "$ha_token_note"
    ui_gutter "Address: $token_base. Steps: $ha_docs"
  else
    ui_gutter "Address for the integration: $token_base. Steps: $ha_docs"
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
  if [ -n "$r_todo" ]; then
    ui_gap
    ui_open "Services you chose that need a step later"
    while IFS= read -r item; do
      [ -z "$item" ] || ui_gutter "  $item"
    done <<EOF
$r_todo
EOF
  fi

  ui_gap
  ui_open "Backups and updates"
  ui_gutter "Marshal backs up its data every night into the data volume (/data/backups). That is the same disk: copy the backups off this machine ($backup_docs)."
  ui_gutter "Update later: cd $dir && ./update.sh"
  if [ "$problem_count" -eq 0 ]; then
    ui_summary "Marshal is running."
    exit 0
  fi
  ui_summary "Marshal is running, with $problem_count open problem$([ "$problem_count" -eq 1 ] || printf s)."
  exit 2
}

# ---- Main

main() {
  version=
  allow_root=0
  assume_yes=0
  start=ask
  secrets_dir=
  while [ $# -gt 0 ]; do
    case $1 in
      --dir) [ $# -ge 2 ] || fail "--dir needs a folder."; dir=$2; shift 2 ;;
      --version) [ $# -ge 2 ] || fail "--version needs a version."; version=$2; shift 2 ;;
      --allow-root) allow_root=1; shift ;;
      --yes | -y) assume_yes=1; shift ;;
      --start) start=yes; shift ;;
      --no-start) start=no; shift ;;
      --secrets) [ $# -ge 2 ] || fail "--secrets needs a folder."; secrets_dir=$2; shift 2 ;;
      --help | -h) sed -n '2,25p' "$0" 2>/dev/null | sed 's/^# \{0,1\}//'; exit 0 ;;
      --) shift; break ;;
      *) fail "Unknown option $1." "See --help." ;;
    esac
  done

  case $MARSHAL_VERSION in __*) MARSHAL_VERSION=latest ;; esac
  [ -n "$version" ] || version=$MARSHAL_VERSION

  ui_title "Marshal installer"

  if [ "$(id -u)" -eq 0 ] && [ "$allow_root" != 1 ]; then
    fail "Do not run the installer as root: the installed files would belong to root." "Run it as your own user (in the docker group), or pass --allow-root."
  fi

  # Docker first: without it nothing is written.
  command -v docker >/dev/null 2>&1 || fail "Docker is not installed." "Marshal runs in Docker: $docs"
  docker info >/dev/null 2>&1 || fail "Docker does not answer: is the daemon running, and is your user allowed to use it?" "See $docs"
  docker compose version >/dev/null 2>&1 || fail "The Docker Compose plugin is missing." "See $docs"
  ui_info "Docker and Compose found."

  interactive=-it
  for argument in "$@"; do
    [ "$argument" != --non-interactive ] || interactive=-i
  done
  if [ -n "$secrets_dir" ]; then
    [ "$interactive" = -i ] || fail "--secrets needs -- --non-interactive." "The wizard reads the files of the folder as the answers to its secret questions."
    [ -d "$secrets_dir" ] || fail "The secrets folder $secrets_dir does not exist."
    secrets_dir=$(cd "$secrets_dir" && pwd)
  fi

  if [ -z "$dir" ]; then
    if have_tty && [ "$assume_yes" != 1 ]; then
      ui_gap
      ui_open "Install folder"
      ui_prompt "Folder [./marshal]: "
      IFS= read -r dir <"$tty_device" || dir=
    fi
    [ -n "$dir" ] || dir=./marshal
  fi
  mkdir -p "$dir" || fail "Cannot create $dir."
  dir=$(cd "$dir" && pwd)
  tmp=$(mktemp -d)
  ui_info "Installing into $dir"
  rm -f "$dir/$result_name"

  have_tty || [ "$interactive" = -i ] || fail "No terminal for the wizard." "Run it in a terminal, or pass: -- --non-interactive (see the marshal init reference)."
  collect_host_facts "$dir"
  [ -z "$facts_address" ] || ui_info "This host: $facts_address${facts_name:+ ($facts_name)}"

  ui_gap
  phase=wizard
  run_wizard "$@"
  case $wizard_status in
    0) ;;
    3)
      ui_warn "Part of the answers could not be applied (see above)."
      add_problem "Part of your answers was not applied by the setup." "Read the lines marked \"Not applied\" above, then change it by hand or run the installer again."
      ;;
    130) ui_summary "Cancelled; nothing was written."; exit 130 ;;
    *) fail "The setup did not finish." "Read the message above, then run the installer again; files already written are kept." ;;
  esac
  read_result "$dir/$result_name" || fail "The setup finished without a result file." "Run the installer again."
  rm -f "$dir/$result_name"
  phase=written
  [ "$r_changed" != yes ] || : >"$dir/$pending_name"
  [ "$r_changed" = yes ] || ui_info "The setup changed nothing; checking that Marshal runs as set up."

  if [ "$start" = ask ]; then
    # Without a terminal there is nobody to ask: start, as that is what running the installer means.
    if have_tty; then
      if ask_yes "Start Marshal now?" y; then start=yes; else start=no; fi
    else
      start=yes
    fi
  fi
  if [ "$start" != yes ]; then
    phase=finished
    ui_gap
    ui_info "Not started. Start it, and finish downloading the models, by running this installer again, or: cd $dir && docker compose up -d"
    while IFS= read -r model; do
      [ -z "$model" ] || ui_info "  docker compose exec ollama ollama pull $model"
    done <<EOF
$r_models
EOF
    ui_summary "Marshal is installed but not running."
    [ "$problem_count" -eq 0 ] || exit 2
    exit 0
  fi

  start_marshal
  print_ending
}

if [ -z "${MARSHAL_INSTALL_LIB:-}" ]; then
  main "$@"
fi
