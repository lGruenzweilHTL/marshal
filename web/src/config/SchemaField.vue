<script setup lang="ts">
import { Plus, Trash2 } from 'lucide-vue-next'
import { computed, inject, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { AppButton, Badge, Field, Switch } from '../ui'
import { formatPath, sourceFor, type FormSchema, type Segment } from './configPatch'
import { formKey } from './formContext'
import SecretNameField from './SecretNameField.vue'

/**
 * One field of a schema form, chosen by the schema node: text, number, switch, select, duration, secret name, list,
 * map or a nested group. Values flow through `v-model`; `undefined` means "not set". Parts the YAML patcher cannot
 * edit (raw-only paths) and free-form values show a link to the raw editor instead.
 */
const props = defineProps<{ schema: FormSchema | boolean | undefined; segments: Segment[]; label: string; hideLabel?: boolean }>()
const model = defineModel<unknown>()
const ctx = inject(formKey)!
const { t } = useI18n()

type Kind = 'object' | 'map' | 'list' | 'boolean' | 'number' | 'enum' | 'string' | 'duration' | 'secret' | 'free'
const node = computed<FormSchema | null>(() => (props.schema && typeof props.schema === 'object' ? props.schema : null))
const types = computed(() => {
  const type = node.value?.type
  return (Array.isArray(type) ? type : type ? [type] : []).filter((entry) => entry !== 'null')
})
const kind = computed<Kind>(() => {
  const schema = node.value
  if (!schema) return 'free'
  if (schema.enum) return 'enum'
  if (schema['x-marshal'] === 'secretName') return 'secret'
  if (schema['x-marshal'] === 'duration') return 'duration'
  if (types.value.includes('array')) return schema.items && typeof schema.items === 'object' ? 'list' : 'free'
  if (types.value.includes('object') || schema.properties) {
    if (schema.properties) return 'object'
    return schema.additionalProperties && typeof schema.additionalProperties === 'object' ? 'map' : 'free'
  }
  if (types.value.includes('boolean')) return 'boolean'
  if (types.value.includes('integer') || types.value.includes('number')) return 'number'
  if (types.value.includes('string')) return 'string'
  return 'free'
})

const path = computed(() => formatPath(props.segments))
const rawOnly = computed(() => ctx.rawOnly.value.some((entry) => path.value === entry || path.value.startsWith(`${entry}.`) || path.value.startsWith(`${entry}[`)))
const source = computed(() => (ctx.sources.value ? sourceFor(ctx.sources.value, props.segments) : null))
const locked = computed(() => source.value?.locked === true)
const disabled = computed(() => ctx.readonly.value || locked.value)
const leaf = computed(() => !['object'].includes(kind.value))

const record = computed(() => (model.value && typeof model.value === 'object' && !Array.isArray(model.value) ? (model.value as Record<string, unknown>) : {}))
const items = computed(() => (Array.isArray(model.value) ? (model.value as unknown[]) : []))

function setChild(key: string, value: unknown) {
  const next = { ...record.value }
  if (value === undefined) delete next[key]
  else next[key] = value
  model.value = next
}
function setItem(index: number, value: unknown) {
  const next = [...items.value]
  next[index] = value
  model.value = next
}
const blank = (schema: FormSchema | boolean | undefined): unknown => {
  const type = schema && typeof schema === 'object' ? ([] as string[]).concat(schema.type ?? []) : []
  return type.includes('object') || (schema && typeof schema === 'object' && schema.properties) ? {} : type.includes('boolean') ? false : type.includes('array') ? [] : ''
}
function addItem() {
  model.value = [...items.value, blank(node.value?.items)]
}
function removeItem(index: number) {
  model.value = items.value.filter((_, at) => at !== index)
}

/** Items that are groups sit in a box and align to the top; single controls align to the centre of their remove button. */
const boxedItems = computed(() => typeof blank(node.value?.items) !== 'string' && blank(node.value?.items) !== false)

const mapBoxed = computed(() => typeof blank(node.value?.additionalProperties as FormSchema) !== 'string' && blank(node.value?.additionalProperties as FormSchema) !== false)
const newKey = ref('')
const keyTaken = computed(() => newKey.value in record.value)
function addKey() {
  const key = newKey.value.trim()
  if (!key || key in record.value) return
  setChild(key, blank(node.value?.additionalProperties as FormSchema))
  newKey.value = ''
}

function setNumber(value: string | number | null | undefined) {
  model.value = value === '' || value === null || value === undefined || Number.isNaN(Number(value)) ? undefined : Number(value)
}
const hint = computed(() => {
  const schema = node.value
  if (kind.value === 'duration') return t('configEditor.form.durationHint')
  if (kind.value === 'number' && schema?.minimum !== undefined && schema.maximum !== undefined) return t('configEditor.form.range', { min: schema.minimum, max: schema.maximum })
  return undefined
})
const text = computed(() => (typeof model.value === 'string' ? model.value : model.value === undefined || model.value === null ? '' : String(model.value)))
</script>

<template>
  <!-- Raw-only parts and free-form values: the patcher cannot (or the form does not) edit them. -->
  <div v-if="rawOnly || kind === 'free'" class="leaf free" :data-field="path">
    <span class="t-label">{{ label }}</span>
    <p class="t-body-s ink-2">{{ rawOnly ? t('configEditor.form.rawOnly') : t('configEditor.form.free') }}</p>
    <AppButton variant="ghost" size="sm" :label="t('configEditor.form.openRaw')" data-test="raw-link" @click="ctx.openRaw()" />
  </div>

  <fieldset v-else-if="kind === 'object'" class="group" :data-field="path || undefined">
    <legend v-if="label" class="t-label">{{ label }}</legend>
    <SchemaField
      v-for="(child, key) in node!.properties"
      :key="key"
      :schema="child"
      :segments="[...segments, key]"
      :label="String(key)"
      :model-value="record[key]"
      @update:model-value="setChild(String(key), $event)"
    />
  </fieldset>

  <fieldset v-else-if="kind === 'list'" class="group" :data-field="path">
    <legend class="t-label">{{ label }}</legend>
    <div v-for="(item, index) in items" :key="index" class="row" :class="{ boxed: boxedItems }">
      <SchemaField :schema="node!.items" :segments="[...segments, index]" :label="`${label} ${index + 1}`" hide-label :model-value="item" @update:model-value="setItem(index, $event)" />
      <AppButton v-if="!ctx.readonly.value" variant="ghost" icon-only :icon="Trash2" :label="t('configEditor.form.remove', { name: `${label} ${index + 1}` })" :data-test="`remove-${path}-${index}`" @click="removeItem(index)" />
    </div>
    <p v-if="!items.length" class="t-body-s ink-3">{{ t('configEditor.form.empty') }}</p>
    <div v-if="source" class="meta"><Badge :tone="source.origin === 'variable' ? 'warning' : 'neutral'" :data-source="source.origin" :label="t(`configEditor.form.source.${source.origin}`, { name: source.variable ?? '' })" /></div>
    <div v-if="!ctx.readonly.value && !locked"><AppButton variant="secondary" size="sm" :icon="Plus" :label="t('configEditor.form.addItem')" :data-test="`add-${path}`" @click="addItem" /></div>
  </fieldset>

  <fieldset v-else-if="kind === 'map'" class="group" :data-field="path">
    <legend class="t-label">{{ label }}</legend>
    <div v-for="(_, key) in record" :key="key" class="row" :class="mapBoxed ? 'boxed' : 'keyed'" :data-map-entry="key">
      <SchemaField :schema="node!.additionalProperties as FormSchema" :segments="[...segments, String(key)]" :label="String(key)" :model-value="record[key]" @update:model-value="setChild(String(key), $event)" />
      <AppButton v-if="!ctx.readonly.value" variant="ghost" icon-only :icon="Trash2" :label="t('configEditor.form.remove', { name: String(key) })" :data-test="`remove-${path}-${key}`" @click="setChild(String(key), undefined)" />
    </div>
    <p v-if="!Object.keys(record).length" class="t-body-s ink-3">{{ t('configEditor.form.empty') }}</p>
    <div v-if="source" class="meta"><Badge :tone="source.origin === 'variable' ? 'warning' : 'neutral'" :data-source="source.origin" :label="t(`configEditor.form.source.${source.origin}`, { name: source.variable ?? '' })" /></div>
    <form v-if="!ctx.readonly.value && !locked" class="add-key" @submit.prevent="addKey">
      <div :data-test="`new-key-${path}`" class="grow"><Field v-model="newKey" :label="t('configEditor.form.newKey', { name: label })" mono :error="keyTaken ? t('configEditor.form.keyTaken') : null" /></div>
      <AppButton variant="secondary" :icon="Plus" :label="t('configEditor.form.addKey')" :disabled="!newKey.trim() || keyTaken" :data-test="`add-key-${path}`" @click="addKey" />
    </form>
  </fieldset>

  <div v-else class="leaf" :data-field="path">
    <Switch v-if="kind === 'boolean'" :model-value="model === true" :label="label" :disabled="disabled" @update:model-value="model = $event" />
    <Field v-else-if="kind === 'enum'" :model-value="text" kind="select" :label="label" :disabled="disabled" @update:model-value="model = $event === '' ? undefined : $event">
      <option value="">{{ t('configEditor.form.unset') }}</option>
      <option v-for="option in node!.enum" :key="String(option)" :value="option">{{ option }}</option>
    </Field>
    <SecretNameField v-else-if="kind === 'secret'" :model-value="typeof model === 'string' ? model : undefined" :label="label" :hide-label="hideLabel" @update:model-value="model = $event" />
    <Field v-else-if="kind === 'number'" :model-value="text" kind="number" :label="label" :hint="hint" :disabled="disabled" :hide-label="hideLabel" @update:model-value="setNumber" />
    <Field v-else :model-value="text" :label="label" :hint="hint" :hide-label="hideLabel" :disabled="disabled" :mono="kind === 'duration'" :placeholder="kind === 'duration' ? '00:01:00' : undefined" @update:model-value="model = $event === '' ? undefined : $event" />
    <div v-if="source && leaf && !['list', 'map'].includes(kind)" class="meta">
      <Badge :tone="source.origin === 'variable' ? 'warning' : 'neutral'" :data-source="source.origin" :label="t(`configEditor.form.source.${source.origin}`, { name: source.variable ?? '' })" />
      <span v-if="locked" class="t-body-s ink-3">{{ t('configEditor.form.locked') }}</span>
    </div>
  </div>
</template>

<style scoped>
.group {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  min-width: 0;
  margin: 0;
  padding: var(--space-3) 0 0;
  border: 0;
}
.group > .group,
.row.boxed > .group {
  padding: var(--space-3);
  border: 1px solid var(--line);
  border-radius: var(--radius-md);
}
legend {
  padding: 0;
  margin-bottom: var(--space-1);
}
.leaf {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  min-width: 0;
}
.free {
  align-items: flex-start;
}
.row {
  display: flex;
  align-items: center;
  gap: var(--space-2);
}
.row.boxed {
  align-items: flex-start;
}
.row.keyed {
  align-items: flex-end;
}
.row > :first-child {
  flex: 1;
  min-width: 0;
}
.meta {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}
.add-key {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  gap: var(--space-2);
}
.grow {
  flex: 1 1 160px;
  min-width: 0;
}
</style>
