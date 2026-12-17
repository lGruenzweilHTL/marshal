<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { Badge, CodeBlock } from '../ui'
import LineDiffView from './LineDiffView.vue'

/**
 * The files of a plugin as plain text. With `approved` (an update) changed files are open and show the differences,
 * the others are closed.
 */
const props = defineProps<{ files: Record<string, string>; approved?: Record<string, string> | null }>()
const { t } = useI18n()

function changeOf(now: string | undefined, before: string | undefined) {
  if (!props.approved || now === before) return null
  if (before === undefined) return 'new'
  return now === undefined ? 'removed' : 'changed'
}

const entries = computed(() =>
  [...new Set([...Object.keys(props.files), ...Object.keys(props.approved ?? {})])].sort().map((path) => {
    const now = props.files[path]
    const before = props.approved?.[path]
    const change = changeOf(now, before)
    return { path, change, text: now ?? before ?? '', before: before ?? '', open: !props.approved || change !== null }
  }),
)
</script>

<template>
  <div class="files">
    <details v-for="file in entries" :key="file.path" class="file" :open="file.open || undefined" :data-file="file.path">
      <summary>
        <span class="name t-mono-s">{{ file.path }}</span>
        <Badge v-if="file.change" tone="warning" :label="t(`plugins.change.${file.change}`)" />
      </summary>
      <LineDiffView v-if="file.change === 'changed'" :before="file.before" :after="file.text" :before-label="t('plugins.approvedFile')" :after-label="t('plugins.currentFile')" />
      <CodeBlock v-else :code="file.text" />
    </details>
  </div>
</template>

<style scoped>
.files {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.file {
  min-width: 0;
  padding: 0 var(--space-4);
  border-radius: var(--radius-lg);
  background: var(--surface);
  box-shadow: var(--shadow-1);
}
.file[open] {
  padding-bottom: var(--space-4);
}
summary {
  min-height: var(--target);
  padding: var(--space-3) 0;
  border-radius: var(--radius-sm);
  cursor: pointer;
}
summary:focus-visible {
  outline: 2px solid var(--focus);
  outline-offset: 2px;
}
.name {
  margin-right: var(--space-2);
  font-weight: 600;
  overflow-wrap: anywhere;
}
</style>
