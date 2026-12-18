<script setup lang="ts">
import { KeyRound, LogIn } from 'lucide-vue-next'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink, useRoute } from 'vue-router'
import type { Schemas } from '../api/client'
import { useApi } from '../api/inject'
import { useLoad } from '../api/useLoad'
import { AppButton, Banner, ErrorBanner, LoadBoundary } from '../ui'
import AuthLayout from './AuthLayout.vue'
import { returnUrl } from './returnUrl'
import { insecureContext } from './secureContext'

/** The sign-in choices: one button per login provider; local sign-in opens its own page. */
const api = useApi()
const route = useRoute()
const { t } = useI18n()

const providers = useLoad(() => api.call((client) => client.GET('/api/v1/auth/providers')))
const setup = useLoad(() => api.call((client) => client.GET('/api/v1/auth/local/setup')), { isEmpty: () => false })
/** A missing first-run setup is a 404; any other failure of the check is a real error the user should see. */
const setupCheckFailed = computed(() => {
  const error = setup.error.value
  return error !== null && !(error.kind === 'problem' && error.status === 404)
})
const failure = computed(() => {
  const error = route.query.error
  if (typeof error !== 'string' || error === '') return null
  return (
    { access_denied: 'denied', cookie_blocked: 'cookieBlocked', provider_error: 'providerError' } as Record<string, 'denied' | 'cookieBlocked' | 'providerError'>
  )[error] ?? 'failed'
})
const insecure = insecureContext()
const target = computed(() => returnUrl(route.query))

function serverLogin(provider: Schemas['LoginProviderInfo']): string {
  return `${api.baseUrl}/api/v1/auth/login/${encodeURIComponent(provider.name)}?returnUrl=${encodeURIComponent(target.value)}`
}
</script>

<template>
  <AuthLayout>
    <div class="titles">
      <h1 class="t-title-1">{{ t('auth.login.title') }}</h1>
      <p class="ink-2">{{ t('auth.login.intro') }}</p>
    </div>
    <Banner v-if="route.query.reason === 'expired'" tone="info" :title="t('auth.login.expired')" data-test="expired" />
    <Banner v-if="failure" :title="t(`auth.login.${failure}`)" data-test="login-error" />
    <Banner v-if="insecure" tone="warning" :title="t('auth.login.insecure')" data-test="insecure" />

    <LoadBoundary :load="providers">
      <template #default="{ data }">
        <div class="providers">
          <template v-for="(provider, index) in data" :key="provider.name">
            <AppButton
              v-if="provider.type === 'local'"
              :to="{ path: `/login/${provider.name}`, query: { returnUrl: target } }"
              :variant="index === 0 ? 'primary' : 'secondary'"
              size="lg"
              block
              :icon="KeyRound"
              :data-provider="provider.name"
            >
              {{ provider.displayName }}
            </AppButton>
            <AppButton
              v-else
              :href="serverLogin(provider)"
              :variant="index === 0 ? 'primary' : 'secondary'"
              size="lg"
              block
              :icon="LogIn"
              :data-provider="provider.name"
            >
              {{ t('auth.login.with', { provider: provider.displayName }) }}
            </AppButton>
          </template>
        </div>
      </template>
    </LoadBoundary>

    <ErrorBanner v-if="setupCheckFailed && setup.error.value" :error="setup.error.value" :title="t('auth.login.setupCheckFailed')" data-test="setup-check-failed">
      <template #action>
        <AppButton variant="secondary" size="sm" data-test="setup-retry" @click="setup.retry()">{{ t('actions.retry') }}</AppButton>
      </template>
    </ErrorBanner>
    <p v-else-if="setup.data.value?.available" class="t-body-s ink-2">
      {{ t('auth.login.setup') }} <RouterLink to="/setup">{{ t('auth.login.setupLink') }}</RouterLink>
    </p>
  </AuthLayout>
</template>

<style scoped>
.titles {
  display: flex;
  flex-direction: column;
  gap: 6px;
}
.providers {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
</style>
