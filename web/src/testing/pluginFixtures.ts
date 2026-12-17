import type { Schemas } from '../api/client'

/** A plugin that waits for its first approval. */
export function plugin(overrides: Partial<Schemas['PluginInfo']> = {}): Schemas['PluginInfo'] {
  return {
    id: 'sunshade',
    name: 'Sunshade',
    version: '1.0.0',
    description: 'Sunshades and awnings, position and wind protection',
    bundled: false,
    state: 'pending',
    approval: 'pending',
    missing: [],
    problems: [],
    permissions: {
      tools: [
        { name: 'sunshade.status', description: 'Position of <b>every</b> sunshade.', tier: 'safe', trustedOutput: true, methods: ['GET'], persists: false, parameters: { type: 'object', properties: {} } },
        {
          name: 'sunshade.set',
          description: 'Moves one sunshade.',
          tier: 'confirm',
          trustedOutput: false,
          methods: ['GET', 'POST'],
          persists: true,
          parameters: { type: 'object', properties: { name: { type: 'string' }, position: { type: 'integer' } }, required: ['name', 'position'] },
        },
      ],
      connections: [{ name: 'api', url: 'http://shades.lan/', fixedUrl: false, auth: 'header', authFormat: 'Authorization: Bearer {secret}', secret: 'sunshade_token', pinnedCertificate: false }],
      settings: [{ key: 'maxWind', description: 'Wind speed in km/h above which shades stay in', value: '40', required: false }],
      skills: [{ name: 'shade-advice', description: 'When to close.' }],
    },
    ...overrides,
  }
}

export function pluginDetail(overrides: Partial<Schemas['PluginDetail']> = {}): Schemas['PluginDetail'] {
  return {
    plugin: plugin(),
    fingerprint: 'f1',
    files: {
      'plugin.js': 'export function status(args, marshal) {\n  return marshal.http.get("api", "shades").json();\n}\n\nexport function set(args, marshal) {\n  marshal.http.request("api", { method: "POST", path: "move", json: args });\n}\n',
      'plugin.yaml': 'apiVersion: 1\nid: sunshade\nname: Sunshade\nversion: 1.0.0\n',
      'skills/shade-advice/SKILL.md': '---\nname: shade-advice\ndescription: When to close.\n---\nClose them at noon.\n',
    },
    approvedFiles: null,
    approvedPermissions: null,
    firstSeen: '2026-12-17T08:00:00Z',
    decidedAt: null,
    ...overrides,
  }
}
