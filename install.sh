#!/bin/sh
# Marshal installer: checks Docker, runs the setup wizard (`marshal init`) of the released image in a one-shot container and,
# when you agree, starts Marshal. Everything it runs is printed first.
#
#   curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/latest/download/install.sh | sh
#   sh install.sh [--dir <folder>] [--version <x.y.z>] [--allow-root] [--yes] [--start | --no-start] [-- <marshal init options>]
#
#   --dir <folder>    install folder (default: ask, suggesting ./marshal)
#   --version <v>     image version to install (default: the version of this script, `latest` in a checkout)
#   --allow-root      run as root (refused by default: the files would belong to root)
#   --yes             do not ask for the folder (use ./marshal); the wizard still asks, unless
#                     `-- --non-interactive ...` is given: everything after `--` goes to `marshal init`
#   --start           start Marshal at the end without asking
#   --no-start        do not start it and do not ask (also the default without a terminal)
#
# Needs Docker with the Compose plugin. Questions are read from the terminal, so `curl | sh` works.
# The release replaces the placeholder in the next line with the version; the repository keeps the placeholder.
MARSHAL_VERSION=__VERSION__

set -eu

image=ghcr.io/lgruenzweilhtl/marshal
docs=https://lgruenzweilhtl.github.io/marshal/getting-started/requirements/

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

fail() {
  ui_error "$1"
  [ $# -lt 2 ] || ui_info "$2"
  ui_summary "Nothing was installed."
  exit 1
}

# Questions come from the terminal, even when the script itself is piped into sh.
have_tty() { ( : </dev/tty ) 2>/dev/null; }

# ask_yes <question> <default y|n>: the answer is 0 for yes; without a terminal the answer is no.
ask_yes() {
  default=$2
  have_tty || return 1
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

dir=
version=
allow_root=0
assume_yes=0
start=ask
while [ $# -gt 0 ]; do
  case $1 in
    --dir) [ $# -ge 2 ] || fail "--dir needs a folder."; dir=$2; shift 2 ;;
    --version) [ $# -ge 2 ] || fail "--version needs a version."; version=$2; shift 2 ;;
    --allow-root) allow_root=1; shift ;;
    --yes | -y) assume_yes=1; shift ;;
    --start) start=yes; shift ;;
    --no-start) start=no; shift ;;
    --help | -h) sed -n '2,15p' "$0" 2>/dev/null | sed 's/^# \{0,1\}//'; exit 0 ;;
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

if [ -z "$dir" ]; then
  if have_tty && [ "$assume_yes" != 1 ]; then
    ui_gap
    ui_open "Install folder"
    ui_prompt "Folder [./marshal]: "
    IFS= read -r dir </dev/tty || dir=
  fi
  [ -n "$dir" ] || dir=./marshal
fi
mkdir -p "$dir" || fail "Cannot create $dir."
dir=$(cd "$dir" && pwd)
ui_info "Installing into $dir"

ui_gap
interactive=-it
for argument in "$@"; do
  [ "$argument" != --non-interactive ] || interactive=-i
done
have_tty || [ "$interactive" = -i ] || fail "No terminal for the wizard." "Run it in a terminal, or pass: -- --non-interactive (see the marshal init reference)."
if [ "$interactive" = -it ]; then
  run docker run --rm -it --user 0 -v "$dir:/out" "$image:$version" init --out /out --host-uid "$(id -u)" "$@" </dev/tty || fail "The setup did not finish." "Run the installer again; files already written are kept."
else
  # Standard input stays closed: with `curl | sh` it is the script itself.
  run docker run --rm -i --user 0 -v "$dir:/out" "$image:$version" init --out /out --host-uid "$(id -u)" "$@" </dev/null || fail "The setup did not finish." "Run the installer again; files already written are kept."
fi

if [ "$start" = yes ] || { [ "$start" = ask ] && ask_yes "Start Marshal now with docker compose up -d?" y; }; then
  ( cd "$dir" && run docker compose up -d ) || fail "Marshal did not start." "Look at the output above, then run: cd $dir && docker compose up -d"
  ui_summary "Marshal is running. Open http://<this host>:8080/ to set up the admin account."
else
  ui_summary "Done. Start Marshal with: cd $dir && docker compose up -d"
fi
ui_info "Update later with: cd $dir && ./update.sh"
