import type { Router } from 'vue-router'
import type { Api } from '../api/client'
import { configFilesApi } from './configFilesApi'

export const pluginSettingsFile = 'plugins.yaml'
export const pluginSettingsRoute = { name: 'config-editor', params: { path: [pluginSettingsFile] } }

/**
 * Opens `plugins.yaml` in the editor. The file is optional, so it is created empty first; when that fails because it
 * exists or cannot be written, the editor shows its state.
 */
export async function openPluginSettings(api: Api, router: Router) {
  await configFilesApi(api).create(pluginSettingsFile, 'plugins: {}\n')
  await router.push(pluginSettingsRoute)
}
