<script setup lang="ts">
import { computed, provide, ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useApi } from '../api/inject'
import { useLoad } from '../api/useLoad'
import { AppButton, Badge, ErrorBanner } from '../ui'
import { diffValues, sourceFor, type ConfigValueSource, type FormSchema, type PatchOperation } from './configPatch'
import { formKey } from './formContext'
import SchemaField from './SchemaField.vue'

/**
 * A form for the values of a config file, drawn from the file kind's JSON schema. It keeps its own draft of the values
 * and emits `change` with the patch operations that turn `values` into the draft (an empty list when nothing differs).
 * With `sections`, each top-level key is a collapsible section (the `marshal.yaml` view); `sources` adds source badges
 * and locks fields an environment variable sets.
 */
const props = withDefaults(
  defineProps<{
    schema: FormSchema
    values: unknown
    rawOnlyPaths?: readonly string[]
    readonly?: boolean
    sections?: boolean
    sources?: readonly ConfigValueSource[] | null
  }>(),
  { rawOnlyPaths: () => [], readonly: false, sections: false, sources: null },
)
const emit = defineEmits<{ change: [operations: PatchOperation[]]; raw: [] }>()
const { t } = useI18n()
const api = useApi()

const clone = (value: unknown): unknown => JSON.parse(JSON.stringify(value ?? {}))
const draft = shallowRef<unknown>(clone(props.values))
watch(
  () => props.values,
  (values) => (draft.value = clone(values)),
)
function onDraft(value: unknown) {
  draft.value = value
  emit('change', diffValues(props.values, value))
}

// Instance secrets for the secret name widget, loaded only when the schema has one.
const usesSecrets = computed(() => JSON.stringify(props.schema).includes('"secretName"'))
const secrets = usesSecrets.value ? useLoad(() => api.call((client) => client.GET('/api/v1/secrets/instance'))) : null
const added = ref<string[]>([])
const secretNames = computed(() => [...new Set([...(secrets?.data.value ?? []).map((secret) => secret.name), ...added.value])])

provide(formKey, {
  readonly: computed(() => props.readonly),
  rawOnly: computed(() => props.rawOnlyPaths),
  secrets: secretNames,
  sources: computed(() => props.sources),
  openRaw: () => emit('raw'),
  addSecret: (name) => added.value.push(name),
})

const record = computed(() => (draft.value && typeof draft.value === 'object' ? (draft.value as Record<string, unknown>) : {}))
const sectionKeys = computed(() => Object.keys(props.schema.properties ?? {}))
const isGroup = (key: string) => {
  const child = props.schema.properties?.[key]
  return typeof child === 'object' && !!child.properties
}
const isOpen = (key: string) => Object.keys((record.value[key] as object | undefined) ?? {}).length > 0
const locked = (key: string) => (props.sources ?? []).filter((source) => source.origin === 'variable' && source.key.toLowerCase().startsWith(`${key.toLowerCase()}:`)).length
const set = (key: string) => !!props.sources && sourceFor(props.sources, [key]) !== null
function setSection(key: string, value: unknown) {
  const next = { ...record.value }
  if (value === undefined) delete next[key]
  else next[key] = value
  onDraft(next)
}
</script>

<template>
  <ErrorBanner v-if="secrets?.error.value" :error="secrets.error.value" :title="t('configEditor.form.secretsFailed')" data-test="secrets-failed">
    <template #action><AppButton size="sm" data-test="secrets-retry" @click="secrets.retry()">{{ t('actions.retry') }}</AppButton></template>
  </ErrorBanner>
  <div v-if="sections" class="sections">
    <template v-for="key in sectionKeys" :key="key">
      <details v-if="isGroup(key)" class="section" :data-section="key" :open="isOpen(key) || undefined">
        <summary>
          <span class="t-mono strong">{{ key }}</span>
          <Badge v-if="set(key)" tone="neutral" :label="t('configEditor.form.sectionSet')" />
          <Badge v-if="locked(key)" tone="warning" :label="t('configEditor.form.sectionLocked', { count: locked(key) }, locked(key))" />
        </summary>
        <div class="body">
          <SchemaField :schema="schema.properties![key]" :segments="[key]" label="" :model-value="record[key]" @update:model-value="setSection(key, $event)" />
        </div>
      </details>
      <SchemaField v-else :schema="schema.properties![key]" :segments="[key]" :label="key" :model-value="record[key]" @update:model-value="setSection(key, $event)" />
    </template>
  </div>
  <SchemaField v-else :schema="schema" :segments="[]" label="" :model-value="draft" @update:model-value="onDraft" />
</template>

<style scoped>
.sections {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
}
.section {
  border: 1px solid var(--line);
  border-radius: var(--radius-md);
  background: var(--surface);
}
summary {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
  min-height: var(--target);
  padding: 0 var(--space-4);
  cursor: pointer;
}
.strong {
  font-weight: 600;
}
.body {
  padding: 0 var(--space-4) var(--space-4);
}
</style>
