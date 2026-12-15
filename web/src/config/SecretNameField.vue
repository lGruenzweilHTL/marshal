<script setup lang="ts">
import { KeyRound } from 'lucide-vue-next'
import { computed, inject, reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useApi } from '../api/inject'
import { useSubmit } from '../api/useSubmit'
import { AppButton, Dialog, ErrorBanner, Field } from '../ui'
import { formKey } from './formContext'

/**
 * A secret name: free text with the instance secrets as suggestions. "New secret" stores the value through the secret
 * API first (the config API never sees values) and then sets the name.
 */
const props = defineProps<{ label: string; hideLabel?: boolean }>()
const model = defineModel<string | undefined>()
const ctx = inject(formKey)!
const { t } = useI18n()
const api = useApi()

const creating = ref(false)
const draft = reactive({ name: '', value: '' })
const nameError = computed(() => (creating.value && draft.name && !/^[A-Za-z0-9_.-]+$/.test(draft.name) ? t('configEditor.form.secret.nameRule') : null))

function open() {
  draft.name = model.value ?? ''
  draft.value = ''
  creating.value = true
}
const create = useSubmit(async () => {
  const name = draft.name
  const result = await api.call((client) => client.PUT('/api/v1/secrets/instance/{name}', { params: { path: { name } }, body: { value: draft.value } }))
  draft.value = ''
  if (!result.error) {
    ctx.addSecret(name)
    model.value = name
    creating.value = false
  }
  return result
})
</script>

<template>
  <div class="secret">
    <Field :model-value="model ?? ''" :label="props.label" :hide-label="hideLabel" :disabled="ctx.readonly.value" mono @update:model-value="model = String($event ?? '') || undefined" />
    <div v-if="!ctx.readonly.value" class="suggest">
      <button v-for="name in ctx.secrets.value" :key="name" type="button" class="chip t-mono-s" :data-secret="name" :aria-pressed="model === name" @click="model = name">{{ name }}</button>
      <AppButton variant="ghost" size="sm" :icon="KeyRound" :label="t('configEditor.form.secret.new')" data-test="new-secret" @click="open" />
    </div>

    <Dialog :open="creating" :title="t('configEditor.form.secret.title')" :description="t('configEditor.form.secret.body')" @close="creating = false">
      <form class="dialog" @submit.prevent="create.submit()">
        <Field v-model="draft.name" name="newSecretName" :label="t('configEditor.form.secret.name')" :error="nameError" mono required />
        <Field v-model="draft.value" kind="password" name="newSecretValue" :label="t('configEditor.form.secret.value')" :hint="t('configEditor.form.secret.valueHint')" autocomplete="new-password" required />
        <ErrorBanner v-if="create.error.value" :error="create.error.value" />
      </form>
      <template #actions>
        <AppButton @click="creating = false">{{ t('actions.cancel') }}</AppButton>
        <AppButton variant="primary" :loading="create.busy.value" :disabled="!draft.name || !draft.value || !!nameError" data-test="create-secret" @click="create.submit()">{{ t('configEditor.form.secret.create') }}</AppButton>
      </template>
    </Dialog>
  </div>
</template>

<style scoped>
.secret {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  min-width: 0;
}
.suggest {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}
.chip {
  min-height: 32px;
  padding: 0 var(--space-3);
  border: 1px solid var(--line-strong);
  border-radius: var(--radius-pill, 999px);
  background: var(--surface);
  color: var(--ink-2);
  cursor: pointer;
}
.chip[aria-pressed='true'] {
  border-color: var(--accent);
  background: var(--accent-soft);
  color: var(--ink);
}
.dialog {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
</style>
