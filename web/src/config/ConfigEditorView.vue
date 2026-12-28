<script setup lang="ts">
import { History, Plus, Save, Trash2 } from 'lucide-vue-next'
import { computed, onBeforeUnmount, ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import type { ApiError, ProblemError } from '../api/errors'
import { useApi } from '../api/inject'
import { useLoad } from '../api/useLoad'
import { useSubmit } from '../api/useSubmit'
import { useUnsavedChanges } from '../layout/useUnsavedChanges'
import { AppButton, Badge, Banner, Dialog, ErrorBanner, Field, LoadBoundary, LoadState, Page, PageHeader, Segmented, useToasts } from '../ui'
import ConfigHistory from './ConfigHistory.vue'
import { configFilesApi, configKinds, type ConfigFileDetail, type ConfigFileList, type ConfigSources } from './configFilesApi'
import type { FormSchema, PatchOperation } from './configPatch'
import LineDiffView from './LineDiffView.vue'
import RawEditor from './RawEditor.vue'
import SchemaForm from './SchemaForm.vue'

/**
 * The config editor for admins: the editable files of `/config` grouped by kind and a raw editor for the open one.
 * Saves go out with the version they are based on (`If-Match`); validation runs while typing, and the server's errors
 * show at their lines. A file changed on disk meanwhile, a read-only directory and demo mode each have their own state.
 */
const validateDelay = 500

const api = useApi()
const route = useRoute()
const router = useRouter()
const toasts = useToasts()
const { t } = useI18n()
const files = configFilesApi(api)

const list = useLoad<ConfigFileList>(() => files.list(), { isEmpty: () => false })
const forbidden = computed(() => list.error.value?.kind === 'problem' && list.error.value.status === 403)

const path = computed(() => {
  const value = route.params.path
  return (Array.isArray(value) ? value.join('/') : (value ?? '')) as string
})
const groups = computed(() =>
  configKinds
    .map((kind) => ({ kind, files: (list.data.value?.files ?? []).filter((file) => file.kind === kind) }))
    .filter((group) => group.files.length),
)

// The open file: what the server has (base) and what is in the editor.
const file = shallowRef<ConfigFileDetail | null>(null)
const fileState = shallowRef<'idle' | 'loading' | 'error' | 'ready'>('idle')
const fileError = shallowRef<ApiError | null>(null)
const text = ref('')
const baseText = ref('')
const baseVersion = ref('')
// Form or raw: a file with a schema opens as a form; the form saves patch operations, raw saves the whole text.
const preferred = ref<'form' | 'raw'>(route.query.mode === 'raw' ? 'raw' : 'form')
const formOps = shallowRef<PatchOperation[]>([])
const canForm = computed(() => !!file.value?.schema && (file.value.values != null || file.value.text.trim() === ''))
const mode = computed<'form' | 'raw'>(() => (canForm.value ? preferred.value : 'raw'))
const dirty = computed(() => (mode.value === 'form' ? formOps.value.length > 0 : text.value !== baseText.value))
const modeModel = computed({ get: () => mode.value, set: (next: 'form' | 'raw') => void switchMode(next) })
const modeOptions = computed(() => [
  { value: 'form' as const, label: t('configEditor.mode.form') },
  { value: 'raw' as const, label: t('configEditor.mode.raw') },
])
const formValues = computed(() => file.value?.values ?? {})
const sourcesLoad = shallowRef<ConfigSources | null>(null)
async function loadSources() {
  if (file.value?.kind !== 'marshal') {
    sourcesLoad.value = null
    return
  }
  const result = await files.sources()
  if (!result.error) sourcesLoad.value = result.data
}
const restartPending = computed(() => (file.value?.kind === 'marshal' ? (sourcesLoad.value?.restartPending ?? []) : []))

const saved = ref(false)
const restartRequired = ref(false)
const reloadError = ref<string | null>(null)
const serverBlocked = ref<'demo' | 'readOnly' | null>(null)
const blockedReason = computed(() => serverBlocked.value ?? (list.data.value?.blockedReason as 'demo' | 'readOnly' | null | undefined) ?? null)
const blocked = computed(() => blockedReason.value !== null)
const errors = ref<ProblemError[]>([])
const checking = ref(false)
const showHistory = ref(false)

let loadToken = 0
async function loadFile(target: string) {
  const token = ++loadToken
  resetState()
  // The previous file's edits are gone with the navigation that brought us here.
  text.value = baseText.value = ''
  formOps.value = []
  if (!target) {
    file.value = null
    fileState.value = 'idle'
    return
  }
  fileState.value = 'loading'
  const result = await files.read(target)
  if (token !== loadToken) return
  if (result.error) {
    fileError.value = result.error
    fileState.value = 'error'
    return
  }
  adopt(result.data)
  fileState.value = 'ready'
}

/** Takes the server's file as the editor's text and base. */
function adopt(detail: ConfigFileDetail) {
  file.value = detail
  text.value = baseText.value = detail.text
  baseVersion.value = detail.version
  formOps.value = []
  cancelValidation()
  void loadSources()
}

function resetState() {
  saved.value = false
  restartRequired.value = false
  reloadError.value = null
  errors.value = []
  conflict.value = false
  theirs.value = null
  showHistory.value = false
  cancelValidation()
}

// --- validate while typing --------------------------------------------------------------------------------------
let timer: ReturnType<typeof setTimeout> | undefined
let validation = 0
function cancelValidation() {
  clearTimeout(timer)
  validation++
  checking.value = false
}
watch(text, () => {
  if (fileState.value !== 'ready' || mode.value !== 'raw') return
  saved.value = false
  clearTimeout(timer)
  if (!dirty.value) {
    cancelValidation()
    errors.value = []
    return
  }
  timer = setTimeout(() => void validate(), validateDelay)
})
async function validate() {
  const token = ++validation
  checking.value = true
  const result = await files.validate(path.value, text.value)
  if (token !== validation) return
  checking.value = false
  if (!result.error) errors.value = result.data.errors
}
onBeforeUnmount(cancelValidation)
function formChanged(operations: PatchOperation[]) {
  formOps.value = operations
  saved.value = false
}

/** Switches between form and raw, after the server's current version is read again (the other view saved meanwhile). */
async function switchMode(next: 'form' | 'raw') {
  if (next === mode.value) return
  if (dirty.value && !window.confirm(t('configEditor.discardMode'))) return
  preferred.value = next
  await reloading.submit()
}

// --- save -------------------------------------------------------------------------------------------------------
const conflict = ref(false)
const theirs = shallowRef<ConfigFileDetail | null>(null)
const handledCodes = ['config.conflict', 'config.demo', 'config.read_only', 'config.invalid']

const save = useSubmit(async () => {
  cancelValidation()
  const sent = text.value
  const form = mode.value === 'form'
  const result = form ? await files.patch(path.value, formOps.value, baseVersion.value) : await files.save(path.value, sent, baseVersion.value)
  if (result.error) {
    const error = result.error
    if (error.kind === 'problem') {
      if (error.code === 'config.conflict') conflict.value = true
      else if (error.code === 'config.demo') serverBlocked.value = 'demo'
      else if (error.code === 'config.read_only') serverBlocked.value = 'readOnly'
      else if (error.code === 'config.invalid') errors.value = error.errors ?? []
    }
    return result
  }
  if (form) {
    const fresh = await files.read(path.value)
    if (!fresh.error) adopt(fresh.data)
    else baseVersion.value = result.data.version ?? baseVersion.value
  } else {
    baseText.value = sent
    baseVersion.value = result.data.version ?? baseVersion.value
  }
  errors.value = []
  conflict.value = false
  theirs.value = null
  saved.value = true
  restartRequired.value = result.data.restartRequired
  reloadError.value = result.data.reloadError
  list.refresh()
  void loadSources()
  return result
})
const saveError = computed(() => {
  const error = save.error.value
  return error && !(error.kind === 'problem' && error.code && handledCodes.includes(error.code)) ? error : null
})

// --- conflict ---------------------------------------------------------------------------------------------------
const reloading = useSubmit(async () => {
  const result = await files.read(path.value)
  if (!result.error) {
    resetState()
    adopt(result.data)
    list.refresh()
  }
  return result
})
const looking = useSubmit(async () => {
  const result = await files.read(path.value)
  if (!result.error) theirs.value = result.data
  return result
})
/** Keeps the editor's text but bases it on the version now on disk, so the next save replaces that version. */
function keepMine() {
  if (!theirs.value) return
  baseText.value = theirs.value.text
  baseVersion.value = theirs.value.version
  conflict.value = false
  theirs.value = null
}

async function restored() {
  await reloading.submit()
  showHistory.value = true
  toasts.show(t('configEditor.historyPanel.restored'))
}

useUnsavedChanges(() => dirty.value)

const invalidLines = computed(() => errors.value.flatMap((error) => (error.line ? [error.line] : [])))
const summary = computed(() => list.data.value?.files.find((entry) => entry.path === path.value))
// Last, so every ref the first load resets exists.
watch(path, (target) => void loadFile(target), { immediate: true })

// --- create and delete -------------------------------------------------------------------------------------------
const creatable = ['mcp', 'skill', 'template'] as const
type Creatable = (typeof creatable)[number]
const naming: Record<Creatable, { pattern: RegExp; path: (name: string) => string; starter: (name: string) => string }> = {
  mcp: { pattern: /^[a-z0-9]+(?:[-_][a-z0-9]+)*$/, path: (name) => `mcp/${name}.yaml`, starter: (name) => `id: ${name}\ntransport: http\nurl: http://localhost:8080/mcp\n` },
  skill: {
    pattern: /^(?=.{1,64}$)[a-z0-9]+(?:-[a-z0-9]+)*$/,
    path: (name) => `skills/${name}/SKILL.md`,
    starter: (name) => `---\nname: ${name}\ndescription: Describe when the assistant should use this skill.\n---\n\n# ${name}\n`,
  },
  template: { pattern: /^[a-z0-9]+(?:[-_][a-z0-9]+)*$/, path: (name) => `templates/${name}.md`, starter: (name) => `---\nname: ${name}\ndescription: Describe what this template is for.\n---\n\nInstructions for the assistant.\n` },
}
const creating = ref<Creatable | null>(null)
const newName = ref('')
const nameError = computed(() => {
  const kind = creating.value
  const name = newName.value
  if (!kind || !name) return null
  if (!naming[kind].pattern.test(name)) return t('configEditor.create.invalid')
  if (list.data.value?.files.some((entry) => entry.path === naming[kind].path(name))) return t('configEditor.create.exists')
  return null
})
function openCreate(kind: Creatable) {
  newName.value = ''
  creating.value = kind
}
const creator = useSubmit(async () => {
  const kind = creating.value!
  const target = naming[kind].path(newName.value)
  const result = await files.create(target, naming[kind].starter(newName.value))
  if (!result.error) {
    creating.value = null
    list.refresh()
    toasts.show(t('configEditor.create.created', { path: target }))
    await router.push(to(target))
  }
  return result
})

const deleting = ref(false)
const deletable = computed(() => file.value?.kind === 'mcp' || file.value?.kind === 'template' || (file.value?.kind === 'skill' && path.value.endsWith('/SKILL.md')))
const remover = useSubmit(async () => {
  const result = await files.remove(path.value, baseVersion.value)
  if (!result.error) {
    deleting.value = false
    toasts.show(t('configEditor.remove.deleted', { path: path.value }))
    cancelValidation()
    // Edits of the deleted file have nowhere to go, so there is nothing to ask about.
    baseText.value = text.value
    formOps.value = []
    list.refresh()
    await router.push(to(''))
  } else if (result.error.kind === 'problem' && result.error.code === 'config.conflict') {
    deleting.value = false
    conflict.value = true
  }
  return result
})

const to = (target: string) => ({ name: 'config-editor', params: { path: target.split('/') } })

// Phones pick the file in a select. A cancelled leave has to put the open file back into it, so it is drawn again.
const pickerDraw = ref(0)
async function pick(target: string) {
  if (await router.push(to(target))) pickerDraw.value++
}
</script>

<template>
  <Page width="wide">
    <PageHeader :title="t('configEditor.title')" :subtitle="t('configEditor.subtitle')" back="/system/config" :back-label="t('configEditor.back')" />

    <LoadBoundary :load="list" size="page" :error-title="forbidden ? t('configEditor.forbidden') : undefined">
      <template #default>
        <div class="layout">
          <nav class="files" :aria-label="t('configEditor.files')">
            <div v-if="!blocked" class="new">
              <AppButton v-for="kind in creatable" :key="kind" variant="ghost" size="sm" :icon="Plus" :label="t(`configEditor.create.new.${kind}`)" :data-test="`new-${kind}`" @click="openCreate(kind)" />
            </div>
            <Field :key="pickerDraw" class="picker" kind="select" name="configFile" :label="t('configEditor.files')" :model-value="path" @update:model-value="pick(String($event))">
              <option value="" disabled>{{ t('configEditor.pick') }}</option>
              <optgroup v-for="group in groups" :key="group.kind" :label="t(`configEditor.kinds.${group.kind}`)">
                <option v-for="entry in group.files" :key="entry.path" :value="entry.path">{{ entry.path }}{{ entry.reloadError ? ` (${t('configEditor.failedLoad')})` : '' }}</option>
              </optgroup>
            </Field>
            <section v-for="group in groups" :key="group.kind" :data-kind="group.kind">
              <h2 class="t-overline ink-3">{{ t(`configEditor.kinds.${group.kind}`) }}</h2>
              <ul>
                <li v-for="entry in group.files" :key="entry.path">
                  <RouterLink :to="to(entry.path)" class="file t-mono-s" :data-file="entry.path" :aria-current="entry.path === path ? 'page' : undefined">
                    <span class="name">{{ entry.path }}</span>
                    <Badge v-if="entry.reloadError" tone="danger" :label="t('configEditor.failedLoad')" />
                  </RouterLink>
                </li>
              </ul>
            </section>
          </nav>

          <main class="editor">
            <p v-if="fileState === 'idle'" class="t-body-s ink-3">{{ t('configEditor.pick') }}</p>
            <LoadState v-else-if="fileState === 'loading'" state="loading" />
            <LoadState v-else-if="fileState === 'error'" state="error" :title="t('configEditor.loadFailed')" :error="fileError" @retry="loadFile(path)" />

            <template v-else-if="file">
              <div class="bar">
                <div class="title">
                  <h2 class="t-mono strong">{{ path }}</h2>
                  <Badge v-if="summary?.requiresRestart" tone="info" :label="t('configEditor.restartFile')" />
                </div>
                <span class="status t-body-s ink-2" role="status">
                  <template v-if="checking">{{ t('configEditor.validating') }}</template>
                  <span v-else-if="dirty" data-test="dirty">{{ t('configEditor.dirty') }}</span>
                  <span v-else-if="saved" data-test="saved">{{ t('configEditor.saved') }}</span>
                </span>
                <Segmented v-if="canForm" v-model="modeModel" :options="modeOptions" :label="t('configEditor.mode.label')" data-test="mode" />
                <AppButton v-if="deletable && !blocked" variant="ghost" size="sm" :icon="Trash2" :label="t('configEditor.remove.action')" data-test="delete" @click="deleting = true" />
                <AppButton variant="ghost" size="sm" :icon="History" :label="t('configEditor.history')" :aria-pressed="showHistory" data-test="history-toggle" @click="showHistory = !showHistory" />
                <AppButton
                  v-if="!blocked"
                  variant="primary"
                  size="sm"
                  :icon="Save"
                  :label="t('configEditor.save')"
                  :loading="save.busy.value"
                  :disabled="!dirty"
                  data-test="save"
                  @click="save.submit()"
                />
              </div>

              <Banner v-if="blockedReason" tone="info" :title="t(`configEditor.blocked.${blockedReason}`)" data-test="blocked" />
              <Banner v-if="conflict" tone="warning" :title="t('configEditor.conflict.title')" :body="t('configEditor.conflict.body')" data-test="conflict">
                <template #action>
                  <AppButton variant="secondary" size="sm" :label="t('configEditor.conflict.reload')" :loading="reloading.busy.value" data-test="reload" @click="reloading.submit()" />
                  <AppButton v-if="!theirs" variant="secondary" size="sm" :label="t('configEditor.conflict.showMine')" :loading="looking.busy.value" data-test="show-mine" @click="looking.submit()" />
                </template>
              </Banner>
              <div v-if="conflict && theirs" class="diff" data-test="conflict-diff">
                <LineDiffView :before="theirs.text" :after="text" :before-label="t('configEditor.conflict.disk')" :after-label="t('configEditor.conflict.mine')" />
                <div class="diff-actions">
                  <AppButton variant="primary" size="sm" :label="t('configEditor.conflict.overwrite')" data-test="overwrite" @click="keepMine()" />
                  <span class="t-body-s ink-2">{{ t('configEditor.conflict.hint') }}</span>
                </div>
              </div>
              <ErrorBanner v-if="saveError" :error="saveError" />
              <ErrorBanner v-if="reloading.error.value" :error="reloading.error.value" />
              <Banner v-if="reloadError" tone="warning" :title="t('configEditor.reloadError', { message: reloadError })" data-test="reload-error" />
              <Banner v-else-if="saved && restartRequired" tone="info" :title="t('configEditor.restart')" data-test="restart" />
              <Banner v-if="restartPending.length" tone="warning" :title="t('configEditor.restartPending.title')" data-test="restart-pending">
                <span>{{ t('configEditor.restartPending.body') }}</span>
                <span class="keys"><code v-for="key in restartPending" :key="key" class="t-mono-s">{{ key }}</code></span>
              </Banner>
              <p v-if="file.schema && !canForm" class="t-body-s ink-2" data-test="mode-note">{{ t('configEditor.modeNote') }}</p>

              <SchemaForm
                v-if="mode === 'form'"
                :schema="file.schema as FormSchema"
                :values="formValues"
                :raw-only-paths="file.rawOnlyPaths"
                :readonly="blocked"
                :sections="file.kind === 'marshal'"
                :sources="file.kind === 'marshal' ? (sourcesLoad?.sources ?? null) : null"
                :aria-label="t('configEditor.formLabel', { path })"
                role="group"
                @change="formChanged"
                @raw="switchMode('raw')"
              />
              <RawEditor v-else v-model="text" :path="path" :label="t('configEditor.editorLabel', { path })" :readonly="blocked" :invalid-lines="invalidLines" described-by="config-errors" />

              <ul v-if="errors.length" id="config-errors" class="errors" data-test="errors">
                <li v-for="(error, index) in errors" :key="index" :data-error-line="error.line ?? undefined" role="alert">
                  <span v-if="error.line" class="line t-mono-s">{{ t('configEditor.line', { line: error.line }) }}</span>
                  <span v-if="error.path" class="t-mono-s ink-2">{{ error.path }}</span>
                  <span>{{ error.message }}</span>
                </li>
              </ul>

              <ConfigHistory v-if="showHistory" :path="path" :kind="file.kind" :current="baseText" :version="baseVersion" :can-restore="!blocked && !dirty" @restored="restored" />
            </template>
          </main>
        </div>
      </template>
    </LoadBoundary>

    <Dialog :open="!!creating" :title="creating ? t(`configEditor.create.title.${creating}`) : ''" :description="creating ? t(`configEditor.create.rules.${creating}`) : undefined" @close="creating = null">
      <form class="dialog" @submit.prevent="creator.submit()">
        <Field v-model="newName" name="newFileName" :label="t('configEditor.create.name')" mono required />
        <p v-if="nameError" class="name-error t-body-s" data-test="name-error" role="alert">{{ nameError }}</p>
        <ErrorBanner v-if="creator.error.value" :error="creator.error.value" />
      </form>
      <template #actions>
        <AppButton @click="creating = null">{{ t('actions.cancel') }}</AppButton>
        <AppButton variant="primary" :loading="creator.busy.value" :disabled="!newName || !!nameError" data-test="create" @click="creator.submit()">{{ t('configEditor.create.submit') }}</AppButton>
      </template>
    </Dialog>

    <Dialog :open="deleting" :title="t('configEditor.remove.title', { path })" :description="file?.kind === 'skill' ? t('configEditor.remove.bodySkill') : t('configEditor.remove.body')" @close="deleting = false">
      <ErrorBanner v-if="remover.error.value" :error="remover.error.value" />
      <template #actions>
        <AppButton @click="deleting = false">{{ t('actions.cancel') }}</AppButton>
        <AppButton variant="danger" :icon="Trash2" :loading="remover.busy.value" data-test="confirm-delete" @click="remover.submit()">{{ t('configEditor.remove.confirm') }}</AppButton>
      </template>
    </Dialog>
  </Page>
</template>

<style scoped>
.layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-6);
  align-items: start;
}
.files {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
/* Phones get the files as one select, so the open file's content is on the first screen. */
@media (max-width: 959px) {
  .files section {
    display: none;
  }
}
@media (min-width: 960px) {
  .picker {
    display: none;
  }
  .layout {
    grid-template-columns: 280px minmax(0, 1fr);
    gap: var(--space-8);
  }
  .files {
    position: sticky;
    top: var(--space-8);
    max-height: calc(100vh - var(--space-16, 128px));
    overflow-y: auto;
  }
}
.new {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-1);
}
.keys {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
  margin-top: var(--space-1);
}
.dialog {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.name-error {
  margin: 0;
  color: var(--danger);
}
.files h2 {
  margin: 0 0 var(--space-1);
  padding: 0 var(--space-3);
}
.files ul {
  display: flex;
  flex-direction: column;
  gap: 2px;
  margin: 0;
  padding: 0;
  list-style: none;
}
.file {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-2);
  min-height: 36px;
  padding: 0 var(--space-3);
  border-radius: var(--radius-sm);
  color: var(--ink-2);
  text-decoration: none;
}
.file:hover {
  background: var(--surface);
  color: var(--ink);
}
.file[aria-current='page'] {
  background: var(--accent-soft);
  color: var(--ink);
}
.name {
  min-width: 0;
  overflow-wrap: anywhere;
}
.editor {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  min-width: 0;
}
.bar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}
.title {
  display: flex;
  flex: 1 1 220px;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
  min-width: 0;
}
.title h2 {
  margin: 0;
  overflow-wrap: anywhere;
}
.strong {
  font-weight: 600;
}
.diff {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.diff-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-3);
}
.errors {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  margin: 0;
  padding: var(--space-3);
  list-style: none;
  border-radius: var(--radius-md);
  background: var(--danger-soft);
  overflow-wrap: anywhere;
}
.errors li {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
.errors .line {
  font-weight: 600;
}
</style>
