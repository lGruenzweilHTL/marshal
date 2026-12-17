<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import type { Schemas } from '../api/client'
import type { Load } from '../api/useLoad'
import { Badge, Banner, ListCard, ListRow, LoadBoundary } from '../ui'
import { pluginTones, problemPosition, problemText } from './pluginState'

/** Every plugin with its state; each row opens the page with its permissions, files and the decision. */
defineProps<{ load: Load<Schemas['PluginList']> }>()
const { t } = useI18n()

function subtitle(plugin: Schemas['PluginInfo']) {
  if (plugin.problems.length) return problemText(plugin.problems[0]!)
  if (plugin.state === 'incomplete') return t('plugins.missingKeys', { keys: plugin.missing.join(', ') })
  return plugin.description ?? undefined
}
const toolCount = (plugin: Schemas['PluginInfo']) => plugin.permissions?.tools.length ?? 0
</script>

<template>
  <LoadBoundary :load="load" :error-title="t('plugins.loadFailed')">
    <template #default="{ data }">
      <Banner v-if="data.problems.length" tone="warning" :title="t('plugins.unknownSettings')" data-test="plugin-problems">
        <ul class="problems">
          <li v-for="problem in data.problems" :key="problem.path ?? problem.message">
            <span class="t-mono-s">{{ problemPosition(problem) }}</span> {{ problemText(problem) }}
          </li>
        </ul>
      </Banner>
      <p v-if="!data.plugins.length" class="t-body-s ink-3">{{ t('plugins.empty') }}</p>
      <ListCard v-else :label="t('plugins.title')">
        <ListRow v-for="plugin in data.plugins" :key="plugin.id" :title="plugin.name ?? plugin.id" :subtitle="subtitle(plugin)" :to="{ name: 'plugin', params: { id: plugin.id } }" :data-plugin="plugin.id">
          <span class="facts t-body-s ink-3">
            <span v-if="plugin.permissions" class="num">{{ t('plugins.tools', { count: toolCount(plugin) }, toolCount(plugin)) }}</span>
            <span v-if="plugin.bundled">{{ t('plugins.bundled') }}</span>
          </span>
          <template #trail><Badge :tone="pluginTones[plugin.state]" dot :label="t(`plugins.state.${plugin.state}`)" /></template>
        </ListRow>
      </ListCard>
    </template>
  </LoadBoundary>
</template>

<style scoped>
.problems {
  margin: 0;
  padding: 0;
  list-style: none;
  overflow-wrap: anywhere;
}
.facts {
  display: flex;
  flex-wrap: wrap;
  gap: 0 var(--space-3);
}
</style>
