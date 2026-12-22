# shellcheck shell=sh
# shellcheck disable=SC2154
# The health wait of install.sh and update.sh. Both must run on their own (`curl | sh`), so they carry a copy of everything
# between the two marker lines; scripts/health.test.mjs checks that the copies equal this file.
# Needs: health_timeout (seconds to wait) and the install folder as the working directory (docker compose).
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
