<script setup lang="ts">
import { shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import type { ApiError } from '../api/errors'
import { useApi } from '../api/inject'
import { useLoad } from '../api/useLoad'
import { useSubmit } from '../api/useSubmit'
import { useFormat } from '../i18n/locale'
import { AppButton, Badge, Card, ErrorBanner, LoadBoundary, LoadState } from '../ui'
import { configFilesApi, type ConfigHistoryEntry, type ConfigHistorySnapshot } from './configFilesApi'
import LineDiffView from './LineDiffView.vue'

/**
 * Earlier versions of one config file, newest first: pick one to compare it with the saved text (the same side-by-side
 * view the MCP approvals use) and restore it. A restore is a save of the old text: it is checked, audited and kept in
 * the history like any other.
 */
const props = defineProps<{
  path: string
  kind: string
  /** The saved text the diff compares against. */
  current: string
  /** The saved version, sent as `If-Match` when restoring. */
  version: string
  canRestore: boolean
}>()
const emit = defineEmits<{ restored: [] }>()

const api = useApi()
const { t } = useI18n()
const format = useFormat()
const files = configFilesApi(api)

const entries = useLoad<ConfigHistoryEntry[]>(() => files.history(props.path))
const selected = shallowRef<ConfigHistoryEntry | null>(null)
const snapshot = shallowRef<ConfigHistorySnapshot | null>(null)
const snapshotError = shallowRef<ApiError | null>(null)

watch(() => props.path, () => {
  selected.value = null
  snapshot.value = null
  entries.retry()
})
watch(() => props.version, () => entries.refresh())

async function pick(entry: ConfigHistoryEntry) {
  selected.value = entry
  snapshot.value = null
  snapshotError.value = null
  const result = await files.historyEntry(props.path, entry.id)
  if (selected.value?.id !== entry.id) return
  if (result.error) snapshotError.value = result.error
  else snapshot.value = result.data
}

/** The snapshot's text of this file: skill copies key their files relative to the skill folder, others by file name. */
function snapshotText(data: ConfigHistorySnapshot): string {
  const key = props.kind === 'skill' ? props.path.split('/').slice(2).join('/') : (props.path.split('/').pop() ?? props.path)
  return data.files[key] ?? Object.values(data.files)[0] ?? ''
}

const restore = useSubmit(async () => {
  const result = await files.restore(props.path, selected.value!.id, props.version)
  if (!result.error) {
    selected.value = null
    snapshot.value = null
    emit('restored')
  }
  return result
})
</script>

<template>
  <Card class="history" data-test="history">
    <h3 class="t-title-3">{{ t('configEditor.historyPanel.title') }}</h3>
    <p class="t-body-s ink-2">{{ t('configEditor.historyPanel.hint') }}</p>
    <LoadBoundary :load="entries" :empty-title="t('configEditor.historyPanel.empty')">
      <template #default="{ data }">
        <ul class="entries">
          <li v-for="entry in data" :key="entry.id">
            <button type="button" class="entry" :data-history="entry.id" :aria-pressed="selected?.id === entry.id" @click="pick(entry)">
              <span>{{ t('configEditor.historyPanel.saved', { time: format.dateTime(entry.createdAt) }) }}</span>
              <Badge v-if="entry.isFolder" :label="t('configEditor.historyPanel.folder')" />
            </button>
          </li>
        </ul>
      </template>
    </LoadBoundary>

    <p v-if="!selected && entries.state.value === 'ready'" class="t-body-s ink-3">{{ t('configEditor.historyPanel.pick') }}</p>
    <LoadState v-else-if="selected && !snapshot && !snapshotError" state="loading" />
    <LoadState v-else-if="snapshotError" state="error" :error="snapshotError" @retry="selected && pick(selected)" />
    <div v-else-if="selected && snapshot" class="compare" data-test="history-diff">
      <p v-if="snapshotText(snapshot) === current" class="t-body-s ink-2">{{ t('configEditor.historyPanel.same') }}</p>
      <LineDiffView v-else :before="snapshotText(snapshot)" :after="current" :before-label="t('configEditor.historyPanel.before')" :after-label="t('configEditor.historyPanel.after')" />
      <ErrorBanner v-if="restore.error.value" :error="restore.error.value" />
      <div class="actions">
        <AppButton variant="secondary" size="sm" :label="t('configEditor.historyPanel.restore')" :loading="restore.busy.value" :disabled="!canRestore" data-test="restore" @click="restore.submit()" />
        <span v-if="!canRestore" class="t-body-s ink-3">{{ t('configEditor.historyPanel.restoreBlocked') }}</span>
      </div>
    </div>
  </Card>
</template>

<style scoped>
.history {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.entries {
  display: flex;
  flex-direction: column;
  gap: 2px;
  margin: 0;
  padding: 0;
  list-style: none;
  max-height: 220px;
  overflow-y: auto;
}
.entry {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  width: 100%;
  min-height: 36px;
  padding: 0 var(--space-3);
  border: 0;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--ink-2);
  font: var(--text-body-s);
  text-align: left;
  cursor: pointer;
}
.entry:hover {
  background: var(--surface-2);
  color: var(--ink);
}
.entry[aria-pressed='true'] {
  background: var(--accent-soft);
  color: var(--ink);
}
.compare {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-3);
}
</style>
