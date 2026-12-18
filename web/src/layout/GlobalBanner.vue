<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import AppButton from '../ui/AppButton.vue'
import Banner from '../ui/Banner.vue'
import ErrorBanner from '../ui/ErrorBanner.vue'
import { useErrorBanner } from './banner'

const banner = useErrorBanner()
const { t } = useI18n()

function reload() {
  window.location.reload()
}
</script>

<template>
  <div v-if="banner.entries.value.length" class="global-banner">
    <template v-for="entry in banner.entries.value" :key="entry.id">
      <Banner v-if="entry.stale" tone="warning" :title="t('shell.newVersion.title')" :body="t('shell.newVersion.body')" dismissible data-test="new-version" @dismiss="banner.dismiss(entry.id)">
        <template #action><AppButton size="sm" data-test="reload" @click="reload">{{ t('shell.newVersion.reload') }}</AppButton></template>
      </Banner>
      <ErrorBanner v-else :error="entry.error" dismissible @dismiss="banner.dismiss(entry.id)" />
    </template>
  </div>
</template>

<style scoped>
.global-banner {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  padding: var(--space-3) var(--page-gutter) 0;
}
</style>
