<script setup lang="ts">
import { computed } from 'vue'
import { lineDiff } from './lineDiff'

/**
 * Two texts side by side with the lines the other side does not have marked: the diff view of the MCP tool approvals
 * and the config editor (history, conflicts). Text is shown as plain text only.
 */
const props = defineProps<{ before: string; after: string; beforeLabel: string; afterLabel: string }>()
const diff = computed(() => lineDiff(props.before, props.after))
const sides = computed(() => [
  { side: 'before' as const, label: props.beforeLabel },
  { side: 'after' as const, label: props.afterLabel },
])
</script>

<template>
  <div class="sides">
    <figure v-for="entry in sides" :key="entry.side" class="side" :data-side="entry.side">
      <figcaption class="t-label ink-3">{{ entry.label }}</figcaption>
      <pre class="t-mono-s"><span v-for="(line, index) in diff[entry.side]" :key="index" :class="{ changed: line.changed, [entry.side]: line.changed }">{{ line.text }}
</span></pre>
    </figure>
  </div>
</template>

<style scoped>
.sides {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
  gap: var(--space-3);
}
.side {
  min-width: 0;
  margin: 0;
}
pre {
  margin: var(--space-1) 0 0;
  padding: var(--space-2);
  border-radius: var(--radius-sm);
  background: var(--surface-2);
  overflow-x: auto;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}
.changed {
  display: block;
}
.changed.before {
  background: var(--danger-soft);
  text-decoration: line-through;
}
.changed.after {
  background: var(--warning-soft);
}
</style>
