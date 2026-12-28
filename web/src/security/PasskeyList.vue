<script setup lang="ts">
import { Fingerprint, Trash2 } from 'lucide-vue-next'
import { shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import type { Schemas } from '../api/client'
import { useApi } from '../api/inject'
import { useLoad } from '../api/useLoad'
import { useSubmit } from '../api/useSubmit'
import { useFormat } from '../i18n/locale'
import { AppButton, Dialog, ErrorBanner, IconTile, ListCard, ListRow, LoadBoundary } from '../ui'

/** The user's passkeys, each removable after a confirmation. The server refuses to remove the last way to sign in. */
type Passkey = Schemas['LocalPasskey']

/** Counts the passkeys added since the view opened; a change reloads the list. */
const props = defineProps<{ added: number }>()
const api = useApi()
const format = useFormat()
const { t } = useI18n()

const list = useLoad(() => api.call((client) => client.GET('/api/v1/auth/local/passkeys')), { isEmpty: () => false })
watch(
  () => props.added,
  () => list.refresh(),
)

const removing = shallowRef<Passkey | null>(null)
// The failure belongs to the passkey it happened for; the next dialog starts clean.
const failedFor = shallowRef<string | null>(null)
const remove = useSubmit(async () => {
  failedFor.value = removing.value!.id
  const result = await api.call((client) => client.DELETE('/api/v1/auth/local/passkeys/{id}', { params: { path: { id: removing.value!.id } } }))
  // Already gone is as good as removed; the reload shows what is left.
  const gone = result.error?.kind === 'problem' && result.error.code === 'auth.passkey_not_found'
  if (!result.error || gone) {
    removing.value = null
    list.refresh()
  }
  return result
})

function ask(passkey: Passkey) {
  failedFor.value = null
  removing.value = passkey
}
const label = (passkey: Passkey | null) => passkey?.name || t('security.passkeys.unnamed')
</script>

<template>
  <LoadBoundary :load="list">
    <template #default="{ data }">
      <p v-if="!data.length" class="t-body-s ink-3">{{ t('security.passkeys.empty') }}</p>
      <ListCard v-else :label="t('security.passkeys.title')">
        <ListRow v-for="passkey in data" :key="passkey.id" :data-passkey="passkey.id" :title="label(passkey)" :subtitle="t('security.tokens.created', { date: format.date(passkey.createdAt) })">
          <template #lead><IconTile :icon="Fingerprint" /></template>
          <template #trail>
            <AppButton size="sm" variant="ghost" :icon="Trash2" data-test="remove-passkey" @click="ask(passkey)">{{ t('security.passkeys.remove') }}</AppButton>
          </template>
        </ListRow>
      </ListCard>
    </template>
  </LoadBoundary>

  <Dialog :open="!!removing" :title="t('security.passkeys.removeTitle', { name: label(removing) })" :description="t('security.passkeys.removeBody')" @close="removing = null">
    <ErrorBanner v-if="remove.error.value && failedFor === removing?.id" :error="remove.error.value" />
    <template #actions>
      <AppButton @click="removing = null">{{ t('actions.cancel') }}</AppButton>
      <AppButton variant="danger" :icon="Trash2" data-test="confirm-remove-passkey" :loading="remove.busy.value" @click="remove.submit()">{{ t('security.passkeys.remove') }}</AppButton>
    </template>
  </Dialog>
</template>
