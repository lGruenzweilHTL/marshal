const FULL_STORAGE = 0.8;
const TASK_LIMIT = 50;

export function overview(args, marshal) {
  const resources = read(marshal, 'cluster/resources');
  const counts = {};
  for (const status of guestsOf(resources).map(guest => guest.status).sort()) {
    counts[status] = (counts[status] ?? 0) + 1;
  }

  return {
    nodes: resources.filter(entry => entry.type === 'node').map(node => ({
      name: text(node.node) ?? '',
      online: node.status === 'online',
      cpuPercent: round(number(node.cpu) * 100),
      memoryPercent: percent(node.mem, node.maxmem),
      uptimeHours: hours(node.uptime),
    })).sort(by('name')),
    guests: counts,
    fullStorages: storagesOf(resources)
      .filter(storage => storage.total > 0 && storage.used / storage.total > FULL_STORAGE)
      .map(storage => ({ name: storage.name, node: storage.node, percentUsed: percent(storage.used, storage.total) })),
  };
}

export function guests(args, marshal) {
  const { node, status } = args;
  if (status != null && !['running', 'stopped', 'paused'].includes(status)) {
    marshal.fail('invalid_arguments', `Unknown status '${status}'; use running, stopped or paused.`);
  }

  return guestsOf(read(marshal, 'cluster/resources'))
    .filter(guest => node == null || guest.node.toLowerCase() === `${node}`.toLowerCase())
    .filter(guest => status == null || guest.status === status)
    .sort(by('id'));
}

export function storage(args, marshal) {
  return storagesOf(read(marshal, 'cluster/resources')).map(({ used, total, ...storage }) => ({
    ...storage,
    usedGb: gigabytes(used),
    totalGb: gigabytes(total),
    percentUsed: percent(used, total),
  }));
}

export function tasks(args, marshal) {
  const since = args.since == null ? null : parseTime(args.since);
  if (Number.isNaN(since)) {
    marshal.fail('invalid_arguments', `since '${args.since}' is not an ISO 8601 time.`);
  }

  return read(marshal, 'cluster/tasks')
    .filter(task => since === null || number(task.starttime) * 1000 > since)
    .filter(task => args.failedOnly !== true || (text(task.status) ?? 'OK') !== 'OK')
    .sort((a, b) => number(b.starttime) - number(a.starttime))
    .slice(0, TASK_LIMIT)
    .map(task => ({
      type: text(task.type) ?? '',
      guestId: text(task.id) || null,
      node: text(task.node) ?? '',
      user: text(task.user) ?? '',
      start: time(number(task.starttime)),
      end: typeof task.endtime === 'number' ? time(task.endtime) : null,
      status: text(task.status) ?? 'running',
    }));
}

function read(marshal, path) {
  const response = marshal.http.get('api', path, { accept: 'application/json' });
  if (response.status === 401 || response.status === 403) {
    marshal.fail('unavailable', `Proxmox rejected the API token (${response.status}); check the token and its PVEAuditor role.`);
  }
  if (!response.ok) {
    marshal.fail('unavailable', `Proxmox answered ${response.status} for ${path}.`);
  }

  let data;
  try {
    data = response.json().data;
  } catch {
    data = null;
  }
  if (!Array.isArray(data)) {
    marshal.fail('unavailable', `Proxmox sent an unexpected answer for ${path}.`);
  }
  return data;
}

function guestsOf(resources) {
  return resources
    .filter(entry => (entry.type === 'qemu' || entry.type === 'lxc') && entry.template !== 1)
    .map(guest => ({
      id: number(guest.vmid),
      name: text(guest.name) ?? '',
      type: guest.type === 'lxc' ? 'container' : 'vm',
      node: text(guest.node) ?? '',
      status: text(guest.status) ?? 'unknown',
      cpuPercent: round(number(guest.cpu) * 100),
      memoryGb: gigabytes(guest.mem),
      maxMemoryGb: gigabytes(guest.maxmem),
      uptimeHours: hours(guest.uptime),
    }));
}

// cluster/resources lists a shared storage once per node.
function storagesOf(resources) {
  const seen = new Set();
  return resources
    .filter(entry => entry.type === 'storage')
    .map(entry => ({
      name: text(entry.storage) ?? '',
      node: entry.shared === 1 ? null : text(entry.node) ?? '',
      type: text(entry.plugintype) ?? '',
      shared: entry.shared === 1,
      used: number(entry.disk),
      total: number(entry.maxdisk),
    }))
    .filter(storage => {
      const key = `${storage.node ?? ''}/${storage.name}`;
      return !seen.has(key) && seen.add(key);
    })
    .sort((a, b) => by('name')(a, b) || by('node')(a, b));
}

// A time without an offset is UTC.
function parseTime(value) {
  const match = /^(\d{4}-\d{2}-\d{2})(?:[T ](\d{2}:\d{2}(?::\d{2}(?:\.\d+)?)?)(Z|[+-]\d{2}:\d{2})?)?$/i.exec(`${value}`.trim());
  return match ? Date.parse(`${match[1]}T${match[2] ?? '00:00'}${(match[3] ?? 'Z').toUpperCase()}`) : NaN;
}

const time = seconds => `${new Date(seconds * 1000).toISOString().slice(0, 19)}.0000000+00:00`;
const text = value => (typeof value === 'string' ? value : typeof value === 'number' ? `${value}` : null);
const number = value => (typeof value === 'number' ? value : 0);
const round = value => Math.round(value * 10) / 10;
const percent = (used, total) => (number(total) <= 0 ? 0 : round((100 * number(used)) / total));
const gigabytes = bytes => round(number(bytes) / 1024 ** 3);
const hours = seconds => round(number(seconds) / 3600);
const by = key => (a, b) => (a[key] < b[key] ? -1 : a[key] > b[key] ? 1 : 0);
