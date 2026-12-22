# shellcheck shell=sh
# The terminal look of install.sh and update.sh, the same as the `marshal init` wizard (TerminalRenderer): a gutter down the
# left, a marker per line kind, Marshal's ember as the accent. install.sh and update.sh must run on their own (`curl | sh`),
# so they carry a copy of everything between the two marker lines; scripts/style.test.mjs checks that the copies equal this file.
# Colors: 24-bit when COLORTERM says truecolor or 24bit, 256 colors otherwise; none with NO_COLOR (non-empty) or when
# standard output is not a terminal.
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
