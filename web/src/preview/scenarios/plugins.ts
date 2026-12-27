import type { Schemas } from '../../api/client'
import { json, type FakeServer } from '../../testing/fakeServer.ts'
import type { ScenarioName } from './index'

type Plugin = Schemas['PluginInfo']
type Tool = Schemas['PluginToolInfo']

const tool = (name: string, description: string, overrides: Partial<Tool> = {}): Tool => ({
  name,
  description,
  tier: 'safe',
  trustedOutput: false,
  methods: ['GET'],
  persists: false,
  parameters: { type: 'object', properties: {} },
  ...overrides,
})

const statusBefore = tool('sunshade.status', 'Position of every sunshade and the current wind speed.', { trustedOutput: true })
const status: Tool = { ...statusBefore, description: 'Position of every sunshade, the current wind speed and the forecast.' }
const move = tool('sunshade.set', 'Moves one sunshade to a position in percent.', {
  tier: 'confirm',
  methods: ['GET', 'POST'],
  persists: true,
  parameters: { type: 'object', properties: { name: { type: 'string' }, position: { type: 'integer', minimum: 0, maximum: 100 } }, required: ['name', 'position'] },
})
const shades = { name: 'api', url: 'http://shades.lan/', fixedUrl: false, auth: 'header' as const, authFormat: 'Authorization: Bearer {secret}', secret: 'sunshade_token', pinnedCertificate: false }
const settings = [{ key: 'maxWind', description: 'Wind speed in km/h above which shades stay in', value: '40', required: false }]
const skills = [{ name: 'shade-advice', description: 'When to open and close the sunshades.' }]

const before = { tools: [statusBefore], connections: [shades], settings, skills }
const now = { ...before, tools: [status, move], connections: [shades, { name: 'forecast', url: 'https://api.open-meteo.com/', fixedUrl: true, auth: 'none' as const, authFormat: null, secret: null, pinnedCertificate: false }] }

const base: Plugin = { id: '', name: null, version: null, description: null, bundled: false, state: 'active', approval: 'approved', missing: [], problems: [], permissions: null }
export const plugins: Plugin[] = [
  {
    ...base,
    id: 'proxmox',
    name: 'Proxmox',
    version: '1.0.0',
    description: 'Home lab infrastructure: Proxmox nodes, virtual machines, containers, storage and backups',
    bundled: true,
    approval: null,
    permissions: {
      tools: [tool('infra.status', 'Nodes, guests and storage at a glance.'), tool('infra.guest', 'One virtual machine or container.'), tool('infra.backups', 'Latest backups and failures.')],
      connections: [{ name: 'api', url: 'https://pve.local:8006/', fixedUrl: false, auth: 'header', authFormat: 'Authorization: PVEAPIToken={secret}', secret: 'proxmox_token', pinnedCertificate: true }],
      settings: [],
      skills: [],
    },
  },
  { ...base, id: 'sunshade', name: 'Sunshade', version: '1.1.0', description: 'Sunshades and awnings, position and wind protection', state: 'pending', approval: 'pending', permissions: now },
  {
    ...base,
    id: 'waste-calendar',
    name: 'Waste calendar',
    version: '0.3.0',
    description: 'Which bin is collected next',
    state: 'incomplete',
    missing: ['connections.api.url', 'settings.street'],
    permissions: {
      tools: [tool('waste-calendar.next', 'Next collection per bin.')],
      connections: [{ name: 'api', url: null, fixedUrl: false, auth: 'none', authFormat: null, secret: null, pinnedCertificate: false }],
      settings: [{ key: 'street', description: 'Street as the town spells it', value: null, required: true }],
      skills: [],
    },
  },
  { ...base, id: 'ice-rink', state: 'invalid', approval: null, problems: [{ file: 'plugin.yaml', path: 'ports', line: 21, column: 1, message: 'is not a known key.' }] },
]

const script = (forecast: boolean) => `export function status(args, marshal) {
  const shades = marshal.http.get("api", "shades").json();
${forecast ? '  const wind = marshal.http.get("forecast", "v1/forecast?current=wind_speed_10m").json();\n  return { shades, wind: wind.current.wind_speed_10m };' : '  return { shades };'}
}
${forecast ? '\nexport function set(args, marshal) {\n  marshal.http.request("api", { method: "POST", path: "move", json: args });\n  return "Moving.";\n}\n' : ''}`
const manifest = (version: string) => `apiVersion: 1\nid: sunshade\nname: Sunshade\nversion: ${version}\ndescription: Sunshades and awnings, position and wind protection\n`
const skill = '---\nname: shade-advice\ndescription: When to open and close the sunshades.\n---\nClose them above 40 km/h wind.\n'

export function detailOf(plugin: Plugin): Schemas['PluginDetail'] {
  const update = plugin.id === 'sunshade'
  return {
    plugin,
    fingerprint: plugin.bundled ? null : 'preview',
    files: update ? { 'plugin.js': script(true), 'plugin.yaml': manifest('1.1.0'), 'skills/shade-advice/SKILL.md': skill } : { 'plugin.yaml': `apiVersion: 1\nid: ${plugin.id}\n` },
    approvedFiles: update ? { 'plugin.js': script(false), 'plugin.yaml': manifest('1.0.0'), 'skills/shade-advice/SKILL.md': skill } : null,
    approvedPermissions: update ? before : null,
    firstSeen: plugin.bundled ? null : '2026-12-15T18:00:00Z',
    decidedAt: null,
  }
}

/** The plugin endpoints of preview mode; a decision lasts until the page reloads. */
export function previewPlugins(server: FakeServer, scenario: ScenarioName, problem: () => Response) {
  const current = new Map((scenario === 'empty' ? [] : plugins).map((plugin) => [plugin.id, plugin]))
  const answer = (body: () => Response) => () => {
    if (scenario === 'offline') throw new TypeError('Failed to fetch')
    return scenario === 'failing' ? problem() : body()
  }
  const unknown = json.bind(null, 404, { title: 'plugin.unknown', code: 'plugin.unknown', detail: 'There is no such plugin.' })

  server.handle('GET', '/api/v1/config/plugins', answer(() => json(200, { plugins: [...current.values()], problems: [] })))
  server.handle('GET', '/api/v1/config/plugins/{id}', (request) => answer(() => {
    const plugin = current.get(request.path.split('/').at(-1)!)
    return plugin ? json(200, detailOf(plugin)) : unknown()
  })())
  server.handle('POST', '/api/v1/config/plugins/{id}/decision', (request) => answer(() => {
    const plugin = current.get(request.path.split('/').at(-2)!)
    if (!plugin) return unknown()
    const { approve } = JSON.parse(request.body) as { approve: boolean }
    const decided: Plugin = { ...plugin, approval: approve ? 'approved' : 'rejected', state: !approve ? 'rejected' : plugin.missing.length ? 'incomplete' : 'active' }
    current.set(plugin.id, decided)
    return json(200, decided)
  })())
}
