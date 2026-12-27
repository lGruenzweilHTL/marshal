<script setup lang="ts">
import { computed, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink } from 'vue-router'
import type { Schemas } from '../api/client'
import { useApi } from '../api/inject'
import { useLiveEvent, useLiveReconnect } from '../live/liveEvents'
import { useUserSession } from '../session'
import Banner from '../ui/Banner.vue'
import { useOnline } from './online'

/**
 * Health warnings at the top of every page: the highest severity's color, the count and the first message. Dismissing
 * hides it until the set of warning codes changes (kept per browser); the dismissal is forgotten then, so a resolved
 * problem that comes back shows again. One line on phones.
 */
const api = useApi()
const user = useUserSession()
const { t, locale } = useI18n()

const dismissedKey = 'marshal.health.dismissed'
const warnings = shallowRef<Schemas['HealthWarningView'][]>([])
const dismissed = shallowRef(readDismissed())

const codes = computed(() => [...new Set(warnings.value.map((warning) => warning.code))].sort().join(','))
const visible = computed(() => warnings.value.length > 0 && dismissed.value !== codes.value)
const tone = computed(() => (warnings.value.some((warning) => warning.severity === 'error') ? 'danger' : 'warning'))
const first = computed(() => warnings.value[0])
const message = computed(() => (first.value ? (locale.value === 'de' ? first.value.message.de : first.value.message.en) : ''))
const admin = computed(() => user.current.value?.roles.includes('admin') ?? false)
// A single warning's own link; with several, the system view lists them all.
const ownLink = computed(() => (admin.value && warnings.value.length === 1 ? first.value?.link : null))

function readDismissed(): string | null {
  try {
    return localStorage.getItem(dismissedKey)
  } catch {
    return null
  }
}

function dismiss() {
  dismissed.value = codes.value
  try {
    localStorage.setItem(dismissedKey, codes.value)
  } catch {
    // Without storage the banner stays dismissed until the page reloads.
  }
}

function receive(current: Schemas['HealthWarningView'][]) {
  warnings.value = current
  if (dismissed.value === null || dismissed.value === codes.value) return
  dismissed.value = null
  try {
    localStorage.removeItem(dismissedKey)
  } catch {
    // Without storage nothing was kept.
  }
}

async function load() {
  const result = await api.call((client) => client.GET('/api/v1/system/health'))
  // The banner is a hint: a failed read shows nothing, the system view shows the error.
  if (!result.error) receive(result.data.warnings)
}

useLiveEvent('health', 'health.changed', (payload) => receive(payload.warnings))
// Changes while the stream was down are missed; read the current state again.
useLiveReconnect(() => void load())
void load()
// Back online: the health state may have changed while the page could not ask.
const online = useOnline()
watch(online, (now) => now && void load())
</script>

<template>
  <div v-if="visible" class="health-banner" data-test="health-banner" :class="tone">
    <Banner :tone="tone" :title="t('shell.health.title', warnings.length)" dismissible @dismiss="dismiss">
      <span class="count" aria-hidden="true">{{ warnings.length }} · </span>{{ message }}
      <template #action>
        <span class="links">
          <RouterLink v-if="ownLink" :to="ownLink" class="link" data-test="health-open">{{ t('shell.health.open') }}</RouterLink>
          <RouterLink to="/system" class="link" data-test="health-details">{{ t('shell.health.details') }}</RouterLink>
        </span>
      </template>
    </Banner>
  </div>
</template>

<style scoped>
.health-banner {
  padding: var(--space-3) var(--page-gutter) 0;
}
.links {
  display: flex;
  gap: var(--space-3);
}
.link {
  font-weight: 600;
  color: var(--ink);
}
.count {
  display: none;
}
/* Phones: one line with the number and the message, cut off; the system view has the full text. */
@media (max-width: 899px) {
  .health-banner :deep(.banner) {
    align-items: center;
    gap: var(--space-2);
    padding: 0 var(--space-1) 0 var(--space-3);
  }
  .health-banner :deep(.text) {
    display: block;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .health-banner :deep(.title) {
    position: absolute;
    width: 1px;
    height: 1px;
    overflow: hidden;
    clip-path: inset(50%);
  }
  .count {
    display: inline;
    font-weight: 650;
    color: var(--ink);
  }
  .health-banner :deep(.dismiss) {
    margin: 0;
  }
  .links {
    gap: var(--space-2);
  }
}
</style>
