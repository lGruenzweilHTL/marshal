import assert from "node:assert/strict";
import { mkdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { test } from "node:test";
import { runFunctions, sandbox } from "./testlib/shell.mjs";

const fn = (box, snippet, env) => runFunctions(box, snippet, env).out.trim();

test("the LAN address is the source of the route to the internet on Linux (nothing is sent)", () => {
  const box = sandbox();
  box.stub("uname", "echo Linux");
  box.stub("ip", 'echo "1.1.1.1 via 10.0.0.1 dev eth0 src 10.0.0.35 uid 1000"; echo "    cache"');
  assert.equal(fn(box, "host_address"), "10.0.0.35");
});

test("on macOS the address is that of the interface of the default route", () => {
  const box = sandbox();
  box.stub("uname", "echo Darwin");
  box.stub("route", 'printf "   route to: default\\n  interface: en0\\n"');
  box.stub("ipconfig", '[ "$1 $2" = "getifaddr en0" ] && echo 192.168.1.20');
  assert.equal(fn(box, "host_address"), "192.168.1.20");
});

test("without a route the first address of hostname -I outside the Docker networks wins", () => {
  const box = sandbox();
  box.stub("uname", "echo Linux");
  box.stub("hostname", 'if [ "$1" = -I ]; then echo "172.29.77.1 172.17.0.1 10.0.0.35"; else echo box; fi');
  box.stub("docker", 'case "$*" in "network ls"*) echo br1;; "network inspect"*) echo "172.29.77.0/24 ";; esac');
  assert.equal(fn(box, "host_address"), "10.0.0.35");
});

test("no address at all gives an empty answer, not an error", () => {
  const box = sandbox();
  box.stub("uname", "echo Linux");
  assert.equal(runFunctions(box, "host_address; echo end").out.trim(), "end");
});

test("an address that is not an IPv4 address is not used", () => {
  const box = sandbox();
  box.stub("uname", "echo Linux");
  box.stub("ip", 'echo "1.1.1.1 via x dev eth0 src fe80::1 uid 1000"');
  assert.equal(fn(box, "host_address"), "");
});

test("the host name is the short name", () => {
  const box = sandbox();
  box.stub("hostname", 'if [ "$1" = -s ]; then echo claude-dev; else echo claude-dev.lan; fi');
  assert.equal(fn(box, "host_name"), "claude-dev");
});

test("the time zone comes from timedatectl, then /etc/timezone, then the localtime link", () => {
  const box = sandbox();
  box.stub("timedatectl", "echo Europe/Vienna");
  assert.equal(fn(box, "host_timezone"), "Europe/Vienna");

  const other = sandbox();
  const etc = join(other.dir, "etc");
  mkdirSync(etc);
  writeFileSync(join(etc, "timezone"), "America/New_York\n");
  assert.equal(fn(other, "host_timezone", { MARSHAL_TEST_ETC: etc }), "America/New_York");

  const link = sandbox();
  const etc2 = join(link.dir, "etc");
  mkdirSync(etc2);
  link.stub("readlink", "echo /var/db/timezone/zoneinfo/Asia/Tokyo");
  assert.equal(fn(link, "host_timezone", { MARSHAL_TEST_ETC: etc2 }), "Asia/Tokyo");
});

test("a TZ that is a region name wins; garbage is never passed on", () => {
  const box = sandbox();
  assert.equal(fn(box, "host_timezone", { TZ: "Europe/Berlin", MARSHAL_TEST_ETC: box.dir }), "Europe/Berlin");
  box.stub("timedatectl", "echo 'bad zone; rm -rf'");
  assert.equal(fn(box, "host_timezone", { MARSHAL_TEST_ETC: box.dir }), "");
});

test("an NVIDIA runtime in docker info means a GPU", () => {
  const yes = sandbox();
  yes.stub("docker", 'case "$*" in *Runtimes*) echo "runc nvidia ";; esac');
  assert.equal(fn(yes, "host_gpu"), "yes");
  const no = sandbox();
  no.stub("docker", 'case "$*" in *Runtimes*) echo "runc ";; esac');
  assert.equal(fn(no, "host_gpu"), "no");
});

test("free disk is read where Docker keeps its data, else in the install folder, in whole GB", () => {
  const box = sandbox();
  box.stub("docker", 'case "$*" in *DockerRootDir*) echo "' + box.dir + '";; esac');
  box.stub("df", 'printf "Filesystem 1024-blocks Used Available Capacity Mounted on\\n/dev/x 100 50 21474836 70%% /\\n"');
  assert.equal(fn(box, `host_free_disk_gb "${box.dir}"`), "20");
  const none = sandbox();
  none.stub("docker", "exit 0");
  none.stub("df", 'printf "h\\n/dev/x 100 50 5242880 70%% /\\n"');
  assert.equal(fn(none, `host_free_disk_gb "${none.dir}"`), "5");
});

test("memory is read from /proc/meminfo (rounded to GB) or from sysctl on macOS", () => {
  const box = sandbox();
  const proc = join(box.dir, "proc");
  mkdirSync(proc);
  writeFileSync(join(proc, "meminfo"), "MemTotal:       16345600 kB\nMemFree: 1 kB\n");
  assert.equal(fn(box, "host_memory_gb", { MARSHAL_TEST_PROC: proc }), "16");
  const mac = sandbox();
  mac.stub("sysctl", "echo 17179869184");
  assert.equal(fn(mac, "host_memory_gb", { MARSHAL_TEST_PROC: mac.dir }), "16");
});

test("used ports come from ss, then lsof, then netstat, sorted and without duplicates", () => {
  const ss = sandbox();
  ss.stub("ss", 'printf "State Recv-Q Send-Q Local Address:Port Peer Address:Port Process\\nLISTEN 0 4096 0.0.0.0:8080 0.0.0.0:*\\nLISTEN 0 4096 [::]:8080 [::]:*\\nLISTEN 0 128 127.0.0.1:22 0.0.0.0:*\\nLISTEN 0 1 *:8443 *:*\\n"');
  assert.equal(fn(ss, "host_used_ports"), "22,8080,8443");
  const lsof = sandbox();
  lsof.stub("lsof", 'printf "COMMAND PID USER FD TYPE DEVICE SIZE/OFF NODE NAME\\nnode 1 me 3u IPv4 0x1 0t0 TCP *:3000 (LISTEN)\\nx 2 me 4u IPv6 0x2 0t0 TCP [::1]:5000 (LISTEN)\\n"');
  assert.equal(fn(lsof, "host_used_ports"), "3000,5000");
  const netstat = sandbox();
  netstat.stub("netstat", 'printf "Proto Recv-Q Send-Q Local Address Foreign Address State\\ntcp4 0 0 *.8123 *.* LISTEN\\ntcp4 0 0 10.0.0.2.51000 1.2.3.4.443 ESTABLISHED\\n"');
  assert.equal(fn(netstat, "host_used_ports"), "8123");
});

test("the bridge networks of Docker with their IPv4 subnet become name=subnet,...", () => {
  const box = sandbox();
  box.stub("docker", `case "$*" in
  "network ls"*) printf 'bridge\\nproxy\\nv6only\\n';;
  "network inspect"*) case "$*" in *proxy*) echo "172.20.0.0/16 ";; *v6only*) echo "fd00::/64 ";; *) echo "172.17.0.0/16 ";; esac;;
esac`);
  assert.equal(fn(box, "host_networks"), "bridge=172.17.0.0/16,proxy=172.20.0.0/16");
});

test("the pinned subnet is the first /24 of the list that no Docker network and no route uses", () => {
  const box = sandbox();
  box.stub("uname", "echo Linux");
  box.stub("docker", `case "$*" in "network ls"*) echo a; echo b;; "network inspect"*) case "$*" in *" a") echo 172.29.77.0/24;; *) echo 172.29.78.128/25;; esac;; esac`);
  box.stub("ip", 'echo "172.29.79.0/24 dev tun0 scope link"; echo "default via 10.0.0.1 dev eth0"; echo "10.0.0.0/24 dev eth0 src 10.0.0.35"');
  assert.equal(fn(box, "free_subnet"), "172.29.80.0/24");
});

test("free_subnet says nothing when the whole list is taken", () => {
  const box = sandbox();
  box.stub("uname", "echo Linux");
  box.stub("ip", 'echo "172.29.0.0/16 dev tun0 scope link"');
  assert.equal(fn(box, "free_subnet"), "");
});

test("ip_in_cidr and cidr_overlap do the arithmetic", () => {
  const box = sandbox();
  const yes = (snippet) => runFunctions(box, snippet).code === 0;
  assert.ok(yes("ip_in_cidr 172.29.77.9 172.29.77.0/24"));
  assert.ok(!yes("ip_in_cidr 172.29.78.9 172.29.77.0/24"));
  assert.ok(yes("cidr_overlap 10.0.0.0/8 10.1.2.0/24"));
  assert.ok(!yes("cidr_overlap 10.0.0.0/24 10.0.1.0/24"));
});
