<script setup lang="ts">
import { Check, Pencil, X } from 'lucide-vue-next'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import type { Schemas } from '../api/client'
import { useApi } from '../api/inject'
import { useLoad } from '../api/useLoad'
import { useSubmit } from '../api/useSubmit'
import { AppButton, Badge, Banner, CodeBlock, Dialog, ErrorBanner, LoadBoundary, Page, PageHeader, Section, useToasts, type BannerTone } from '../ui'
import { settingsYaml } from './pluginChanges'
import PluginFiles from './PluginFiles.vue'
import PluginPermissions from './PluginPermissions.vue'
import { openPluginSettings } from './pluginSettings'
import { pluginTones, problemPosition, problemText } from './pluginState'

/**
 * One plugin: its state, what it may do, its files and, last, the decision. An approval names the fingerprint of the
 * version on screen; when the files changed meanwhile, the new version is loaded and has to be read again.
 */
type Detail = Schemas['PluginDetail']

const api = useApi()
const route = useRoute()
const router = useRouter()
const toasts = useToasts()
const { t } = useI18n()
const id = String(route.params.id)

const detail = useLoad<Detail>(() => api.call((client) => client.GET('/api/v1/config/plugins/{id}', { params: { path: { id } } })))
const forbidden = computed(() => detail.error.value?.kind === 'problem' && detail.error.value.status === 403)
const stale = ref(false)
const withdrawing = ref(false)

const isUpdate = (data: Detail) => data.plugin.approval !== 'approved' && data.approvedFiles !== null
const decidable = (data: Detail) => !data.plugin.bundled && data.plugin.state !== 'invalid' && data.plugin.approval !== null

function notice({ plugin, approvedFiles }: Detail): { tone: BannerTone; key: string; body?: string } | null {
  if (plugin.state === 'invalid') return { tone: 'danger', key: 'invalid' }
  if (plugin.state === 'disabled') return { tone: 'info', key: plugin.bundled ? 'bundledOff' : 'disabled' }
  if (plugin.state === 'incomplete') return plugin.missing.length ? { tone: 'warning', key: 'incomplete', body: 'incompleteBody' } : { tone: 'warning', key: 'wrongValues' }
  if (plugin.state === 'rejected') return { tone: 'info', key: 'rejected', body: 'rejectedBody' }
  if (plugin.state === 'pending') return approvedFiles ? { tone: 'warning', key: 'update', body: 'updateBody' } : { tone: 'warning', key: 'pending', body: 'pendingBody' }
  return plugin.bundled ? { tone: 'info', key: 'bundled' } : null
}

const decision = useSubmit(async (fingerprint: string, approve: boolean, message: 'approved' | 'rejected' | 'withdrawn') => {
  const result = await api.call((client) => client.POST('/api/v1/config/plugins/{id}/decision', { params: { path: { id } }, body: { fingerprint, approve } }))
  withdrawing.value = false
  stale.value = result.error?.kind === 'problem' && result.error.code === 'plugin.changed'
  if (!result.error) toasts.show(t(`plugins.${message}`, { id }))
  if (!result.error || stale.value) detail.refresh()
  return result
})
</script>

<template>
  <Page>
    <LoadBoundary :load="detail" size="page" :error-title="forbidden ? t('plugins.forbidden') : undefined">
      <template #default="{ data }">
        <PageHeader :title="data.plugin.name ?? data.plugin.id" :subtitle="data.plugin.description ?? undefined" back="/system/config#plugins" :back-label="t('plugins.back')" />
        <div class="facts t-body-s ink-2">
          <Badge :tone="pluginTones[data.plugin.state]" dot :label="t(`plugins.state.${data.plugin.state}`)" />
          <span class="t-mono-s">{{ data.plugin.id }}</span>
          <span v-if="data.plugin.version">{{ t('plugins.version', { version: data.plugin.version }) }}</span>
        </div>

        <Banner v-if="stale" tone="warning" :title="t('plugins.notice.stale')" :body="t('plugins.notice.staleBody')" data-test="stale" />
        <Banner v-else-if="notice(data)" :tone="notice(data)!.tone" :title="t(`plugins.notice.${notice(data)!.key}`)" data-test="notice">
          <template v-if="notice(data)!.body" #default>{{ t(`plugins.notice.${notice(data)!.body}`) }}</template>
        </Banner>

        <ul v-if="data.plugin.problems.length" class="problems" data-test="problems">
          <li v-for="(problem, index) in data.plugin.problems" :key="index">
            <span class="t-mono-s">{{ problemPosition(problem) }}</span>
            <span>{{ problemText(problem) }}</span>
          </li>
        </ul>
        <CodeBlock v-if="data.plugin.missing.length" :code="settingsYaml(data.plugin.id, data.plugin.missing)" data-test="missing" />
        <div v-if="!data.plugin.bundled && (data.plugin.state === 'incomplete' || data.plugin.state === 'disabled')">
          <AppButton :icon="Pencil" :label="t('plugins.openSettings')" data-test="open-settings" @click="openPluginSettings(api, router)" />
        </div>

        <Section v-if="data.plugin.permissions" :title="t('plugins.permissions')">
          <PluginPermissions :permissions="data.plugin.permissions" :approved="isUpdate(data) ? data.approvedPermissions : null" />
        </Section>

        <Section v-if="Object.keys(data.files).length" :title="t('plugins.files')">
          <p class="hint t-body-s ink-2">{{ t(isUpdate(data) ? 'plugins.filesUpdateHint' : 'plugins.filesHint') }}</p>
          <PluginFiles :key="data.fingerprint ?? ''" :files="data.files" :approved="isUpdate(data) ? data.approvedFiles : null" />
        </Section>

        <Section v-if="decidable(data)" :title="t('plugins.decision')">
          <p class="hint t-body-s ink-2">{{ t('plugins.decisionHint') }}</p>
          <ErrorBanner v-if="decision.error.value && !stale" :error="decision.error.value" />
          <div class="actions">
            <AppButton v-if="data.plugin.approval === 'approved'" variant="danger" :label="t('plugins.withdraw')" data-test="withdraw" @click="withdrawing = true" />
            <template v-else>
              <AppButton variant="primary" :icon="Check" :label="t('plugins.approve')" :loading="decision.busy.value" data-test="approve" @click="decision.submit(data.fingerprint!, true, 'approved')" />
              <AppButton v-if="data.plugin.approval === 'pending'" :icon="X" :label="t('plugins.reject')" :disabled="decision.busy.value" data-test="reject" @click="decision.submit(data.fingerprint!, false, 'rejected')" />
            </template>
          </div>
        </Section>

        <Dialog :open="withdrawing" :title="t('plugins.withdrawTitle', { name: data.plugin.name ?? data.plugin.id })" :description="t('plugins.withdrawBody')" @close="withdrawing = false">
          <template #actions>
            <AppButton :label="t('actions.cancel')" @click="withdrawing = false" />
            <AppButton variant="danger" :label="t('plugins.withdraw')" :loading="decision.busy.value" data-test="confirm-withdraw" @click="decision.submit(data.fingerprint!, false, 'withdrawn')" />
          </template>
        </Dialog>
      </template>
    </LoadBoundary>
  </Page>
</template>

<style scoped>
.facts,
.actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-3);
}
.hint {
  margin: 0;
}
.problems {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  margin: 0;
  padding: 0;
  list-style: none;
  overflow-wrap: anywhere;
}
.problems li {
  display: flex;
  flex-direction: column;
}
</style>
