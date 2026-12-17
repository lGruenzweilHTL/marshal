<script setup lang="ts">
import { computed } from 'vue'
import { I18nT, useI18n } from 'vue-i18n'
import type { Schemas } from '../api/client'
import { Badge, Card, CodeBlock } from '../ui'
import { changes, names, sameConnection, sameMethods, sameParameters, sameTool, type Changed } from './pluginChanges'

/**
 * What a plugin may do, in plain sentences. With `approved` (an update) every difference to the approved version is
 * marked and its earlier value shown. All names and descriptions are the plugin's text and shown as text only.
 */
type Tool = Schemas['PluginToolInfo']
type Connection = Schemas['PluginConnectionInfo']
const props = defineProps<{ permissions: Schemas['PluginPermissions']; approved?: Schemas['PluginPermissions'] | null }>()
const { t } = useI18n()

const approved = computed(() => props.approved ?? undefined)
const tools = computed(() => changes(props.permissions.tools, approved.value?.tools, sameTool))
const connections = computed(() => changes(props.permissions.connections, approved.value?.connections, sameConnection))
const skills = computed(() => changes(props.permissions.skills, approved.value?.skills, (a, b) => a.description === b.description))
const settings = computed(() => changes(props.permissions.settings.map((setting) => ({ ...setting, name: setting.key })), approved.value?.settings.map((setting) => ({ ...setting, name: setting.key })), (a, b) => a.description === b.description))
const removed = computed(() => [
  ...names(props.permissions.tools, approved.value?.tools),
  ...names(props.permissions.connections, approved.value?.connections),
  ...names(props.permissions.skills, approved.value?.skills),
])

const tier = (tool: Tool) => t(`plugins.tier.${tool.tier ?? 'confirm'}`)
const output = (tool: Tool) => t(`plugins.output.${tool.trustedOutput ? 'trusted' : 'untrusted'}`)
const writes = (tool: Tool) => tool.methods.some((method) => method !== 'GET')
const methods = (tool: Tool) => t(writes(tool) ? 'plugins.writes' : 'plugins.reads', { methods: tool.methods.join(', ') })

/** One line per right; `care` marks what makes a tool more powerful than the cautious default. */
function rights({ item, before }: Changed<Tool>) {
  const right = (key: string, text: (tool: Tool) => string, care: boolean, same: boolean) => ({ key, text: text(item), care, before: before && !same ? text(before) : null })
  return [
    right('tier', tier, item.tier === 'safe', item.tier === before?.tier),
    right('methods', methods, writes(item), !before || sameMethods(item, before)),
    right('output', output, item.trustedOutput, item.trustedOutput === before?.trustedOutput),
    ...(item.persists && !writes(item) ? [{ key: 'persists', text: t('plugins.persists'), care: true, before: null }] : []),
  ]
}

const pretty = (schema: unknown) => JSON.stringify(schema, null, 2)
const hasArguments = (tool: Tool) => Object.keys((tool.parameters as { properties?: object } | null)?.properties ?? {}).length > 0
</script>

<template>
  <div class="permissions">
    <p v-if="removed.length" class="t-body-s ink-2" data-test="removed">{{ t('plugins.removed', { names: removed.join(', ') }) }}</p>

    <Card v-if="tools.length" :title="t('plugins.part.tools')">
      <ul class="entries">
        <li v-for="entry in tools" :key="entry.item.name" class="entry" :data-tool="entry.item.name">
          <div class="head">
            <span class="t-mono-s strong">{{ entry.item.name }}</span>
            <Badge v-if="entry.change" tone="warning" :label="t(`plugins.change.${entry.change}`)" data-change />
          </div>
          <p>{{ entry.item.description }}</p>
          <p v-if="entry.before && entry.before.description !== entry.item.description" class="t-body-s ink-2">{{ t('plugins.before', { value: entry.before.description }) }}</p>
          <ul class="rights t-body-s">
            <li v-for="right in rights(entry)" :key="right.key" :class="{ care: right.care }">
              {{ right.text }}
              <span v-if="right.before" class="before">{{ t('plugins.before', { value: right.before }) }}</span>
            </li>
            <li v-if="entry.before && !sameParameters(entry.item, entry.before)">{{ t('plugins.argumentsChanged') }}</li>
          </ul>
          <details v-if="hasArguments(entry.item)" class="t-body-s">
            <summary>{{ t('plugins.parameters') }}</summary>
            <CodeBlock :code="pretty(entry.item.parameters)" />
          </details>
        </li>
      </ul>
    </Card>

    <Card :title="t('plugins.part.connections')">
      <p v-if="!connections.length" class="t-body-s ink-2">{{ t('plugins.noConnections') }}</p>
      <ul v-else class="entries">
        <li v-for="entry in connections" :key="entry.item.name" class="entry" :data-connection="entry.item.name">
          <div class="head">
            <span class="t-mono-s strong">{{ entry.item.url ?? entry.item.name }}</span>
            <Badge v-if="entry.change" tone="warning" :label="t(`plugins.change.${entry.change}`)" data-change />
          </div>
          <p v-if="entry.before?.fixedUrl && entry.before.url !== entry.item.url" class="t-body-s ink-2">{{ t('plugins.before', { value: entry.before.url }) }}</p>
          <ul class="rights t-body-s">
            <li>{{ t(`plugins.connection.${entry.item.fixedUrl ? 'fixed' : entry.item.url ? 'yours' : 'noUrl'}`) }}</li>
            <li>
              <template v-if="entry.item.auth === 'none'">{{ t('plugins.connection.none') }}</template>
              <I18nT v-else :keypath="`plugins.connection.${entry.item.secret ? 'secret' : 'noSecret'}`" scope="global">
                <template #secret><span class="t-mono-s">{{ entry.item.secret }}</span></template>
                <template #format><span class="t-mono-s">{{ entry.item.authFormat ?? 'HTTP Basic' }}</span></template>
              </I18nT>
            </li>
            <li v-if="entry.item.pinnedCertificate">{{ t('plugins.connection.pinned') }}</li>
          </ul>
        </li>
      </ul>
    </Card>

    <Card v-if="skills.length" :title="t('plugins.part.skills')">
      <p class="t-body-s ink-2">{{ t('plugins.skillsHint') }}</p>
      <ul class="entries">
        <li v-for="entry in skills" :key="entry.item.name" class="entry" :data-permission-skill="entry.item.name">
          <div class="head">
            <span class="t-mono-s strong">{{ entry.item.name }}</span>
            <Badge v-if="entry.change" tone="warning" :label="t(`plugins.change.${entry.change}`)" data-change />
          </div>
          <p>{{ entry.item.description }}</p>
        </li>
      </ul>
    </Card>

    <Card v-if="settings.length" :title="t('plugins.part.settings')">
      <ul class="entries">
        <li v-for="entry in settings" :key="entry.item.key" class="entry" :data-setting="entry.item.key">
          <div class="head">
            <span class="t-mono-s strong">{{ entry.item.key }}</span>
            <Badge v-if="entry.change" tone="warning" :label="t(`plugins.change.${entry.change}`)" data-change />
          </div>
          <p>{{ entry.item.description }}</p>
          <p class="t-body-s ink-2">{{ entry.item.value === null ? t('plugins.settingMissing') : t('plugins.settingValue', { value: entry.item.value }) }}</p>
        </li>
      </ul>
    </Card>
  </div>
</template>

<style scoped>
.permissions {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
p {
  margin: 0;
  overflow-wrap: anywhere;
}
.entries,
.rights {
  margin: 0;
  padding: 0;
  list-style: none;
}
.entry {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  padding: var(--space-4) 0;
  border-top: 1px solid var(--line);
}
.entry:first-child {
  padding-top: var(--space-2);
  border-top: 0;
}
.entry:last-child {
  padding-bottom: 0;
}
.head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
  overflow-wrap: anywhere;
}
.strong {
  font-weight: 600;
}
.rights {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  color: var(--ink-2);
}
.care {
  color: var(--ink);
  font-weight: 600;
}
.before {
  display: block;
  color: var(--ink-2);
  font-weight: 400;
}
summary {
  display: list-item;
  min-height: var(--target);
  padding: var(--space-3) 0;
  border-radius: var(--radius-sm);
  cursor: pointer;
  color: var(--accent-text);
}
summary:focus-visible {
  outline: 2px solid var(--focus);
  outline-offset: 2px;
}
</style>
