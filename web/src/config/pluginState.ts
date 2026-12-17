import type { Schemas } from '../api/client'
import type { Tone } from '../ui'

export const pluginTones: Record<Schemas['PluginState'], Tone> = {
  active: 'success',
  pending: 'warning',
  rejected: 'neutral',
  invalid: 'danger',
  disabled: 'neutral',
  incomplete: 'warning',
}

/** `plugin.yaml:21:1 ports is not a known key.` without the unknown parts. */
export const problemPosition = (problem: Schemas['PluginIssue']) => [problem.file, problem.line, problem.line ? problem.column : null].filter((part) => part != null).join(':')
export const problemText = (problem: Schemas['PluginIssue']) => [problem.path, problem.message].filter(Boolean).join(' ')
