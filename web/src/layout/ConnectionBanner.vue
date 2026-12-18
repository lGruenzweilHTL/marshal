<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useLiveEvents } from '../live/liveEvents'
import Banner from '../ui/Banner.vue'
import { useOnline } from './online'

/**
 * Says why what is on screen may be out of date: the browser is offline, or the live stream is down and views stop
 * updating by themselves until it is back.
 */
const { t } = useI18n()
const online = useOnline()
const paused = useLiveEvents()?.paused
</script>

<template>
  <div v-if="!online || paused" class="connection">
    <Banner v-if="!online" tone="offline" :title="t('shell.offline.title')" :body="t('shell.offline.body')" data-test="offline" />
    <Banner v-else tone="warning" :title="t('shell.paused.title')" :body="t('shell.paused.body')" data-test="live-paused" />
  </div>
</template>

<style scoped>
.connection {
  padding: var(--space-3) var(--page-gutter) 0;
}
</style>
