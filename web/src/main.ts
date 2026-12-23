import { startApp } from './bootstrap'
import { registerServiceWorker } from './pwa/registerServiceWorker'

startApp()
// Production builds only: development and preview serve no worker.
if (import.meta.env.PROD) {
  window.addEventListener('load', () => void registerServiceWorker(), { once: true })
}
