import type { FakeConfigOptions } from '../../testing/fakeConfig'
import type { ScenarioName } from './index'

const duration = '^-?(\\d+\\.)?\\d{2}:\\d{2}:\\d{2}(\\.\\d{1,7})?$'
const restart = 'restartRequired'
const secret = { type: ['string', 'null'], 'x-marshal': 'secretName' }
const section = (properties: Record<string, unknown>) => ({ type: 'object', 'x-marshal': restart, properties })

const marshalSchema = {
  type: 'object',
  'x-marshal': restart,
  properties: {
    http: section({ pathBase: { type: ['string', 'null'] }, port: { type: ['integer', 'null'], minimum: 1, maximum: 65535 } }),
    ha: section({ url: { type: ['string', 'null'] }, tokenSecret: secret }),
    agent: section({ maxSteps: { type: 'integer', minimum: 1, maximum: 50 }, turnTimeout: { type: ['string', 'null'], pattern: duration, 'x-marshal': 'duration' }, demo: { type: 'boolean' } }),
    web: section({ searxng: { type: 'object', 'x-marshal': restart, properties: { url: { type: ['string', 'null'] }, apiKeySecret: secret } } }),
    configEditing: section({ historyLimit: { type: 'integer', minimum: 1, maximum: 1000 } }),
  },
}
const marshalValues = {
  http: { pathBase: '/marshal', port: 8080 },
  ha: { url: 'http://homeassistant.local:8123', tokenSecret: 'ha_token' },
  agent: { maxSteps: 8, turnTimeout: '00:01:30' },
  web: { searxng: { url: 'http://searxng.local:8080' } },
  configEditing: { historyLimit: 50 },
}
const marshalText = `http:
  pathBase: /marshal
  port: 8080
ha:
  url: http://homeassistant.local:8123
  tokenSecret: ha_token
agent:
  maxSteps: 8
  turnTimeout: "00:01:30"
web:
  searxng:
    url: http://searxng.local:8080
configEditing:
  historyLimit: 50
`

const riskSchema = {
  type: 'object',
  properties: {
    rules: {
      type: 'array',
      items: { type: 'object', properties: { tool: { type: 'string' }, tier: { enum: ['safe', 'confirm', 'forbidden'] }, match: true, args: true } },
    },
  },
}
const riskValues = { rules: [{ tool: 'ha.lock_*', tier: 'confirm' }, { tool: 'printer.gcode', tier: 'forbidden' }] }
const riskText = '# First match wins.\nrules:\n  - tool: ha.lock_*\n    tier: confirm\n  - tool: printer.gcode\n    tier: forbidden\n'

const satellitesSchema = {
  type: 'object',
  properties: { satellites: { type: 'object', additionalProperties: { type: 'object', properties: { verbosity: { enum: ['brief', 'normal', 'detailed'] }, area: { type: ['string', 'null'] } } } } },
}
const satellitesValues = { satellites: { 'assist_satellite.kitchen': { verbosity: 'brief', area: 'Kitchen' }, 'assist_satellite.office': { verbosity: 'normal' } } }
const satellitesText = 'satellites:\n  assist_satellite.kitchen:\n    verbosity: brief\n    area: Kitchen\n  assist_satellite.office:\n    verbosity: normal\n'

const mcpSchema = {
  type: 'object',
  properties: {
    id: { type: 'string' },
    transport: { enum: ['http', 'stdio'] },
    url: { type: ['string', 'null'] },
    command: { type: ['string', 'null'] },
    args: { type: 'array', items: { type: 'string' } },
    description: { type: ['string', 'null'] },
    authTokenSecret: secret,
    envSecrets: { type: 'array', items: { type: 'object', properties: { variable: { type: 'string' }, secret } } },
    untrusted: { type: 'boolean' },
    untrustedTools: { type: 'array', items: { type: 'string' } },
    pinTools: { type: 'boolean' },
  },
}
const haValues = { id: 'home-assistant', transport: 'http', url: 'http://homeassistant.local:8123/mcp_server/sse', authTokenSecret: 'ha_token', untrusted: false, untrustedTools: ['todo__get_items'], pinTools: true }
const haText = 'id: home-assistant\ntransport: http\nurl: http://homeassistant.local:8123/mcp_server/sse\nauthTokenSecret: ha_token\nuntrusted: false\nuntrustedTools: ["todo__get_items"]\npinTools: true\n'
const notesValues = { id: 'notes-search', transport: 'stdio', command: 'notes-mcp', args: ['--repo', '/data/notes', '--read-only'], untrusted: true, envSecrets: [{ variable: 'NOTES_TOKEN', secret: 'notes_repo_token' }] }
const notesText = 'id: notes-search\ntransport: stdio\ncommand: notes-mcp\nargs: ["--repo", "/data/notes", "--read-only"]\nuntrusted: true\nenvSecrets:\n  - variable: NOTES_TOKEN\n    secret: notes_repo_token\n'

const skillSchema = { type: 'object', properties: { name: { type: 'string' }, description: { type: 'string' }, 'allowed-tools': { type: 'array', items: { type: 'string' } } } }
const printingValues = { name: 'printing', description: 'Klipper, slicing and print troubleshooting.' }
const printingText = '---\nname: printing\ndescription: Klipper, slicing and print troubleshooting.\n---\n\n# Printing\n\nUse printer.status before answering.\n'

const templateSchema = {
  type: 'object',
  properties: {
    name: { type: 'string' },
    description: { type: 'string' },
    modelTier: { enum: ['fast', 'standard', 'strong'] },
    tools: { type: 'array', items: { type: 'string' } },
    skills: { type: ['array', 'null'], items: { type: 'string' } },
    maxSteps: { type: ['integer', 'null'], minimum: 1, maximum: 50 },
    minWakeupInterval: { type: ['string', 'null'], pattern: duration, 'x-marshal': 'duration' },
  },
}
const briefingValues = { name: 'briefing', description: 'Morning briefing task.', modelTier: 'standard', tools: ['calendar.*', 'mail.search', 'printer.status'], skills: ['home'], maxSteps: 12 }
const briefingText = '---\nname: briefing\ndescription: Morning briefing task.\nmodelTier: standard\ntools: ["calendar.*", "mail.search", "printer.status"]\nskills: [home]\nmaxSteps: 12\n---\n\nPrepare the morning briefing.\n'

/**
 * The config editor's data per preview scenario: `normal` is editable, `demo` refuses edits, `empty` is a read-only
 * directory without files and `failing` loads fine but every save fails (422 for most files, a conflict for risk.yaml).
 */
export function previewConfig(scenario: ScenarioName): FakeConfigOptions {
  const normal: FakeConfigOptions = {
    files: {
      'marshal.yaml': marshalText,
      'risk.yaml': riskText,
      'satellites.yaml': satellitesText,
      'mcp/home-assistant.yaml': haText,
      'mcp/notes.yaml': notesText,
      'skills/printing/SKILL.md': printingText,
      'templates/briefing.md': briefingText,
    },
    forms: {
      'marshal.yaml': { schema: marshalSchema, values: marshalValues },
      'risk.yaml': { schema: riskSchema, values: riskValues },
      'satellites.yaml': { schema: satellitesSchema, values: satellitesValues },
      'mcp/home-assistant.yaml': { schema: mcpSchema, values: haValues },
      'mcp/notes.yaml': { schema: mcpSchema, values: notesValues },
      'skills/printing/SKILL.md': { schema: skillSchema, values: printingValues },
      'templates/briefing.md': { schema: templateSchema, values: briefingValues },
    },
    sources: {
      sources: [
        { key: 'http:pathBase', origin: 'file', variable: null },
        { key: 'http:port', origin: 'file', variable: null },
        { key: 'ha:url', origin: 'variable', variable: 'MARSHAL__HA__URL' },
        { key: 'ha:tokenSecret', origin: 'file', variable: null },
        { key: 'agent:maxSteps', origin: 'file', variable: null },
        { key: 'agent:turnTimeout', origin: 'file', variable: null },
        { key: 'web:searxng:url', origin: 'file', variable: null },
        { key: 'configEditing:historyLimit', origin: 'file', variable: null },
      ],
      restartPending: ['agent:maxSteps'],
    },
    history: {
      'risk.yaml': [{ id: '20261214T090000Z', createdAt: '2026-12-14T09:00:00Z', files: { 'risk.yaml': '# First match wins.\nrules:\n  - tool: ha.lock_*\n    tier: confirm\n' } }],
    },
  }
  if (scenario === 'demo') return { ...normal, blockedReason: 'demo' }
  if (scenario === 'empty') return { files: {}, blockedReason: 'readOnly' }
  if (scenario === 'failing') {
    const refused = [{ path: 'rules[0].tier', line: 4, column: 11, message: 'The tier must be safe, confirm or forbidden.' }]
    return { ...normal, validate: () => refused, validatePatch: () => refused, alwaysConflict: ['risk.yaml'] }
  }
  return normal
}
