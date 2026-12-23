# shellcheck shell=sh
# shellcheck disable=SC2154,SC2034
# The host facts of install.sh and update.sh (the LAN address, name, time zone, GPU, disk, memory, ports, networks, a free subnet). Both must run on
# their own (`curl | sh`), so they carry a copy of everything between the two marker lines; scripts/shared.test.mjs checks that the copies
# equal this file. MARSHAL_TEST_ETC and MARSHAL_TEST_PROC replace /etc and /proc in tests.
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
