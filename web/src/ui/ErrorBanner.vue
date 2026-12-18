<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import type { ApiError } from '../api/errors'
import { errorMessage } from '../api/errorMessage'
import Banner from './Banner.vue'

/** A failed call next to a form or in the global banner: its message in the interface language and the trace id. */
const props = withDefaults(defineProps<{ error: ApiError; title?: string; dismissible?: boolean }>(), { title: undefined, dismissible: false })
const emit = defineEmits<{ dismiss: [] }>()
const i18n = useI18n()
const message = computed(() => errorMessage(props.error, i18n))
const trace = computed(() => (props.error.kind === 'problem' ? props.error.traceId : undefined))
const problems = computed(() => (props.error.kind === 'problem' ? (props.error.errors ?? []) : []))
/** A 5xx with no code, detail or errors came from a proxy or a crash before the app answered. */
const emptyBody = computed(() => {
  const error = props.error
  return error.kind === 'problem' && error.status >= 500 && !error.code && !error.detail && !error.errors?.length ? i18n.t('errors.emptyBody', { status: error.status }) : undefined
})
const extra = computed(() => problems.value.length > 0 || !!emptyBody.value)

function where(entry: { path?: string | null; line?: number | null; column?: number | null }): string {
  const position = entry.line ? `${entry.line}${entry.column ? `:${entry.column}` : ''}` : ''
  return [entry.path, position].filter(Boolean).join(' ')
}
</script>

<template>
  <Banner
    :tone="error.kind === 'network' ? 'offline' : 'danger'"
    :title="title ?? message"
    :body="title ? message : undefined"
    :trace="trace"
    :dismissible="dismissible"
    @dismiss="emit('dismiss')"
  >
    <template v-if="extra" #default>
      <span v-if="title">{{ message }}</span>
      <span v-if="emptyBody" class="empty-body">{{ emptyBody }}</span>
      <ul v-if="problems.length" class="problems">
        <li v-for="(entry, index) in problems" :key="index">
          <span v-if="where(entry)" class="where">{{ where(entry) }}: </span>{{ entry.message }}
        </li>
      </ul>
    </template>
    <template v-if="$slots.action" #action><slot name="action" /></template>
  </Banner>
</template>

<style scoped>
.problems {
  margin: 4px 0 0;
  padding-left: 18px;
}
.where {
  font: var(--text-mono-s);
}
.empty-body {
  display: block;
}
</style>
