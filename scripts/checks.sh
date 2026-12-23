# shellcheck shell=sh
# shellcheck disable=SC2154,SC2034
# What install.sh and update.sh do after Marshal is healthy: test the links, run `marshal check`, ask for the setup code, and collect open
# problems for the ending. Both carry a copy of everything between the two marker lines; scripts/shared.test.mjs checks that the copies
# equal this file. Needs: the style functions, tmp (a scratch folder), docs (a link), r_reach and r_links (from the result of the
# setup or the upgrade), and the install folder as the working directory.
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
