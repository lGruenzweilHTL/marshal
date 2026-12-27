<script setup lang="ts">
import { ArrowUp, Copy, History, Hourglass, MessageSquare, Mic, Plus, SearchX, Square } from 'lucide-vue-next'
import { computed, nextTick, onBeforeUnmount, onMounted, ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import type { Schemas } from '../api/client'
import { useApi } from '../api/inject'
import { useLiveEvent, useLiveReconnect } from '../live/liveEvents'
import { AppButton, AppIcon, Banner, ErrorBanner, LoadState, Logo, Page, PageHeader, useDesktop, useMedia, useToasts } from '../ui'
import { renderMarkdown } from './markdown'
import ArtifactCard from '../artifacts/ArtifactCard.vue'
import ConversationList from './ConversationList.vue'
import InputRequestCard from './InputRequestCard.vue'
import RatingButtons from '../runs/RatingButtons.vue'
import ReasoningBlock from './ReasoningBlock.vue'
import ToolTimeline from './ToolTimeline.vue'
import AppHost from './apps/AppHost.vue'
import ChatWidget from './widgets/ChatWidget.vue'
import { chatStore, empty, nextMessageId, toMessages, type Message, type Thread } from './chatStore'
import { readDraft, writeDraft } from './drafts'

/**
 * Written conversation with Marshal over the turn stream: reasoning fills a block that folds away when the reply
 * starts, tool and status events become the reply's timeline, deltas grow the text, and the final event settles it. A question back (continueConversation) offers Yes / No; the answer is an
 * ordinary user turn, judged by the server like a spoken one. Finished replies offer thumbs up and down for their run. `/chat/{id}` opens an earlier conversation: web chats
 * continue, voice and API conversations are read-only. Results of work moved to the background arrive live.
 */
const api = useApi()
const route = useRoute()
const router = useRouter()
const desktop = useDesktop()
const touch = useMedia('(pointer: coarse)')
const toasts = useToasts()
const { t } = useI18n()
const store = chatStore(api)
const draft = ref('')
const list = ref<InstanceType<typeof ConversationList> | null>(null)
const routeId = computed(() => (typeof route.params.id === 'string' && route.params.id ? route.params.id : null))

/** Whether the user is at the end of the page; only then the reply is followed. */
let atEnd = true
const thread = shallowRef<Thread>(initialThread())
const readOnly = computed(() => (thread.value.conversation && !thread.value.conversation.canContinue ? thread.value.conversation : null))
const readOnlyNote = computed(() => {
  const source = readOnly.value?.source
  return source === 'voice' ? t('chat.readOnly.voice') : source === 'api' ? t('chat.readOnly.api') : t('chat.readOnly.closed')
})

/** The reply the user left behind, else the conversation of the route. */
function initialThread(): Thread {
  const id = typeof route.params.id === 'string' && route.params.id ? route.params.id : null
  const found = id ? store.find(id) : (store.left() ?? undefined)
  const chosen = found ?? store.newThread(id)
  store.show(chosen)
  if (found && !id && found.conversationId) void router.replace(`/chat/${found.conversationId}`)
  if (!found && id) void open(chosen, id)
  // A finished reply nobody saw: show it, and bring it up to date with the stored conversation.
  else if (found && !found.busy && !found.error && !found.interrupted) void reload(chosen)
  return chosen
}

function switchTo(next: Thread) {
  store.leave(thread.value, false)
  store.show(next)
  thread.value = next
}

function newChat() {
  switchTo(store.newThread())
  if (routeId.value) void router.push('/chat')
}

function apply(target: Thread, detail: Schemas['ConversationDetail']) {
  target.conversation = detail.conversation
  target.messages = detail.entries.flatMap(toMessages)
  const last = detail.entries.at(-1)
  target.awaitingAnswer = detail.conversation.canContinue && last?.kind === 'turn' && last.continueConversation === true
  target.opening = 'idle'
  target.version++
}

async function fetchDetail(id: string) {
  return api.call((client) => client.GET('/api/v1/conversations/{id}', { params: { path: { id } } }))
}

async function open(target: Thread, id: string) {
  target.opening = 'loading'
  atEnd = true
  const result = await fetchDetail(id)
  if (result.error || !result.data) {
    const notFound = result.error?.kind === 'problem' && result.error.status === 404
    target.opening = notFound ? 'notFound' : 'error'
    target.openError = result.error ?? null
    return
  }
  apply(target, result.data)
}

/** Loads the open conversation again in the background (after a reconnect of the live stream). */
async function reload(target = thread.value) {
  const id = target.conversationId
  if (!id || target.busy || target.opening !== 'idle') return
  const result = await fetchDetail(id)
  if (!target.busy && result.data) apply(target, result.data)
}

watch(routeId, (id) => {
  if (id === thread.value.conversationId) return
  const found = id ? store.find(id) : undefined
  const next = found ?? store.newThread(id)
  atEnd = true
  switchTo(next)
  if (!found && id) void open(next, id)
})

useLiveEvent('conversations', 'conversation.result', (result) => {
  const target = thread.value
  if (result.sessionId !== target.conversationId || target.messages.some((message) => message.taskId === result.taskId)) return
  target.messages.push({ id: nextMessageId(), role: 'assistant', text: result.body, ...empty(), taskId: result.taskId })
  target.version++
})
useLiveReconnect(() => void reload())

// The conversation gets its own URL with its first turn; the history shows it first.
watch(
  () => [thread.value, thread.value.completed] as const,
  ([current, completed], [previous, before]) => {
    if (current !== previous || completed === before || !current.conversationId) return
    if (routeId.value !== current.conversationId) void router.replace(`/chat/${current.conversationId}`)
    list.value?.refresh()
  },
)

// Drafts are kept per conversation; a new chat's draft moves along when the conversation gets its id.
let draftOwner = { thread: thread.value, id: thread.value.conversationId }
draft.value = readDraft(draftOwner.id)
watch(draft, (text) => writeDraft(thread.value.conversationId, text), { flush: 'sync' })
watch(
  () => [thread.value, thread.value.conversationId] as const,
  ([current, id]) => {
    const before = draftOwner
    draftOwner = { thread: current, id }
    if (current !== before.thread) draft.value = readDraft(id)
    else if (id !== before.id) {
      writeDraft(before.id, '')
      writeDraft(id, draft.value)
    }
  },
)
watch(
  () => thread.value.returned,
  () => (draft.value = readDraft(thread.value.conversationId)),
)

// The reply is followed only while the user is at the end of the page; everything, confirm bar included, is then in view.
let lastTop = 0
function onScroll() {
  const root = document.documentElement
  const top = root.scrollTop
  if (root.scrollHeight - top - root.clientHeight <= 48) atEnd = true
  else if (top < lastTop) atEnd = false
  lastTop = top
}
window.addEventListener('scroll', onScroll, { passive: true })

async function followEnd() {
  await nextTick()
  if (atEnd) document.documentElement.scrollTop = document.documentElement.scrollHeight
}
watch(() => [thread.value, thread.value.version, thread.value.opening] as const, followEnd, { immediate: true })
// Images, widgets and forms load after the text and move the end.
const chat = ref<HTMLElement | null>(null)
const resizing = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(() => void followEnd())
onMounted(() => chat.value && resizing?.observe(chat.value))

onBeforeUnmount(() => {
  window.removeEventListener('scroll', onScroll)
  resizing?.disconnect()
  store.leave(thread.value, true)
})

function send(text = draft.value.trim()) {
  if (!text || thread.value.busy) return
  draft.value = ''
  atEnd = true
  void store.send(thread.value, text)
}

async function copy(message: Message) {
  try {
    await navigator.clipboard.writeText(message.text)
    toasts.show(t('chat.copied'))
  } catch (cause) {
    console.error(cause)
    toasts.show(t('chat.copyFailed'))
  }
}

function onKeydown(event: KeyboardEvent) {
  // On a touch keyboard Enter adds a line; the send button sends.
  if (event.key === 'Enter' && !event.shiftKey && !event.isComposing && !touch.value) {
    event.preventDefault()
    send()
  }
}

/** No event of the reply arrived yet: the only time "Thinking…" shows. */
function waiting(message: Message) {
  return !message.text && !message.reasoning && message.steps.length === 0 && message.artifacts.length === 0 && message.widgets.length === 0 && message.apps.length === 0 && message.inputs.length === 0
}

/** The reply that is still streaming. */
function streaming(message: Message) {
  return thread.value.busy && message === thread.value.messages[thread.value.messages.length - 1]
}
</script>

<template>
  <div class="layout" :class="{ split: desktop }">
    <aside v-if="desktop" class="side" :aria-label="t('chat.history.title')">
      <h2 class="t-title-3 side-title">{{ t('chat.history.title') }}</h2>
      <ConversationList ref="list" :active-id="thread.conversation?.id ?? routeId" />
    </aside>

    <Page width="narrow" class="chat">
      <div ref="chat" class="chat-body">
      <PageHeader :title="t('chat.title')" :subtitle="desktop ? t('chat.subtitle') : undefined">
        <template #actions>
          <AppButton v-if="!desktop" :icon="History" icon-only :label="t('chat.history.open')" to="/chat/history" data-test="history" />
          <AppButton :icon="Plus" :icon-only="!desktop" :label="t('chat.newChat')" data-test="new-chat" @click="newChat">{{ t('chat.newChat') }}</AppButton>
        </template>
      </PageHeader>

      <LoadState v-if="thread.opening === 'loading'" state="loading" />
      <LoadState
        v-else-if="thread.opening === 'notFound'"
        state="empty"
        :icon="SearchX"
        :title="t('chat.notFound.title')"
        :body="t('chat.notFound.body')"
        data-test="not-found"
      >
        <AppButton :icon="Plus" data-test="not-found-new-chat" @click="newChat">{{ t('chat.newChat') }}</AppButton>
      </LoadState>
      <LoadState v-else-if="thread.opening === 'error'" state="error" :title="t('chat.loadFailed')" :error="thread.openError" @retry="routeId && open(thread, routeId)" />
      <LoadState v-else-if="thread.messages.length === 0" state="empty" :icon="MessageSquare" :title="t('chat.empty.title')" :body="t('chat.empty.body')" />
      <ol class="thread">
        <li v-for="message in thread.messages" :key="message.id" class="message" :class="message.role" :data-role="message.role">
          <template v-if="message.role === 'user'">
            <span v-if="message.spoken !== undefined" class="spoken" data-test="spoken">
              <AppIcon :icon="Mic" :size="14" />{{ [t('chat.spoken'), message.spoken].filter(Boolean).join(' · ') }}
            </span>
            <p class="bubble">{{ message.text }}</p>
          </template>
          <template v-else>
            <span class="avatar"><Logo variant="tile" :size="28" /></span>
            <div class="reply">
              <span v-if="message.taskId" class="background" data-test="background"><AppIcon :icon="Hourglass" :size="14" />{{ t('chat.background') }}</span>
              <ReasoningBlock
                v-if="message.reasoning || message.reasoningWithheld"
                v-model:open="message.reasoningOpen"
                :text="message.reasoning"
                :streaming="streaming(message) && message.reasoningOpen && !message.text"
                :withheld="message.reasoningWithheld"
              />
              <ToolTimeline v-if="message.steps.length" :steps="message.steps" />
              <!-- eslint-disable-next-line vue/no-v-html -- rendered with HTML disabled and same-origin images only -->
              <div v-if="message.text" class="markdown" v-html="renderMarkdown(message.text)"></div>
              <span v-else-if="streaming(message) && waiting(message)" class="thinking">{{ t('chat.thinking') }}</span>
              <span v-else-if="message.stopped" class="thinking">{{ t('chat.stopped') }}</span>
              <span v-else-if="message.noReply" class="thinking">{{ t('chat.noReply') }}</span>
              <p v-if="message.cutOff" class="cut-off" data-test="cut-off">{{ t('chat.cutOff') }}</p>
              <ArtifactCard v-for="artifact in message.artifacts" :key="artifact.id" :artifact="artifact" />
              <ChatWidget v-for="widget in message.widgets" :key="widget.toolCallId" :widget="widget" />
              <AppHost v-for="app in message.apps" :key="app.appId" :app="app" />
              <InputRequestCard v-for="input in message.inputs" :key="input" :id="input" />
              <p v-if="message.stopped && message.text" class="cut-off" data-test="stopped">{{ t('chat.stopped') }}</p>
              <div v-if="!streaming(message) && (message.text || message.runId)" class="actions">
                <AppButton v-if="message.text" size="sm" variant="ghost" :icon="Copy" icon-only :label="t('chat.copy')" data-test="copy" @click="copy(message)" />
                <RatingButtons v-if="message.runId" :key="message.runId" :run-id="message.runId" :rating="message.rating" />
              </div>
            </div>
          </template>
        </li>
      </ol>

      <p v-if="thread.live" role="status" class="sr-only">{{ thread.live }}</p>
      <p class="sr-only" aria-live="polite" data-test="announce">{{ thread.announcement }}</p>
      <Banner v-if="thread.interrupted" tone="warning" :title="t('chat.interrupted')" />
      <ErrorBanner v-if="thread.error" :error="thread.error" :title="t('chat.failed')" />

      <div v-if="thread.opening === 'idle' && readOnly" class="dock read-only" data-test="read-only">
        <span>{{ readOnlyNote }}</span>
        <AppButton size="sm" variant="primary" :icon="Plus" data-test="read-only-new-chat" @click="newChat">{{ t('chat.newChat') }}</AppButton>
      </div>
      <div v-else-if="thread.opening === 'idle'" class="dock">
        <div v-if="thread.awaitingAnswer" class="answer" data-test="awaiting-answer">
          <span>{{ t('chat.awaiting') }}</span>
          <span class="quick">
            <AppButton size="sm" data-test="no" :disabled="thread.busy" @click="send(t('chat.no'))">{{ t('chat.no') }}</AppButton>
            <AppButton size="sm" variant="primary" data-test="yes" :disabled="thread.busy" @click="send(t('chat.yes'))">{{ t('chat.yes') }}</AppButton>
          </span>
        </div>
        <form class="composer" @submit.prevent="send()">
          <label class="sr-only" for="chat-message">{{ t('chat.message') }}</label>
          <textarea id="chat-message" v-model="draft" rows="1" :placeholder="t('chat.placeholder')" @keydown="onKeydown"></textarea>
          <AppButton v-if="thread.busy" :icon="Square" icon-only :label="t('chat.stop')" data-test="stop" @click="store.stop(thread)" />
          <AppButton v-else type="submit" variant="primary" :icon="ArrowUp" icon-only :label="t('chat.send')" :disabled="!draft.trim()" />
        </form>
      </div>
      </div>
    </Page>
  </div>
</template>

<style scoped>
/* Desktop: the conversation list is a side column that scrolls on its own; the chat keeps its column. */
.split {
  display: grid;
  grid-template-columns: 300px minmax(0, 1fr);
}
.side {
  position: sticky;
  top: 0;
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  height: 100dvh;
  overflow-y: auto;
  padding: var(--space-10) 0 var(--space-6) var(--page-gutter);
}
.side-title {
  min-height: 40px;
  display: flex;
  align-items: center;
}
/* The page fills the viewport so the composer rests at the bottom even before the first message. */
.chat {
  min-height: calc(100dvh - var(--shell-top, 0px) - var(--tabbar-height) - var(--space-6) - env(safe-area-inset-bottom));
  padding-bottom: var(--space-4);
}
@media (min-width: 900px) {
  .chat {
    min-height: 100dvh;
  }
}
/* The page's own column, wrapped so its size can be watched. */
.chat-body {
  display: flex;
  flex-direction: column;
  flex-grow: 1;
  gap: inherit;
}
.actions {
  display: flex;
  align-items: center;
  gap: var(--space-1);
}
.thread {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: 0;
  list-style: none;
}
.message.user {
  display: flex;
  flex-direction: column;
  align-items: flex-end;
  gap: var(--space-1);
  align-self: flex-end;
  max-width: 82%;
}
.spoken,
.background {
  display: inline-flex;
  align-self: flex-end;
  align-items: center;
  gap: 6px;
  color: var(--ink-3);
  font: 500 12px/16px var(--font-sans);
}
.background {
  align-self: flex-start;
  color: var(--accent-text);
}
.bubble {
  padding: 10px 14px;
  border-radius: 18px 18px 6px 18px;
  background: var(--ink);
  color: var(--bg);
  font: var(--text-body);
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}
.message.assistant {
  display: flex;
  align-items: flex-start;
  gap: 10px;
  max-width: 92%;
}
.avatar {
  flex-shrink: 0;
}
.reply {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  min-width: 0;
  font: var(--text-body);
}
.thinking {
  color: var(--ink-3);
}
.cut-off {
  margin: 0;
  color: var(--ink-3);
  font: var(--text-body-s);
}
.markdown :deep(p) {
  margin: 0 0 var(--space-2);
}
.markdown :deep(p:last-child) {
  margin-bottom: 0;
}
.markdown :deep(code) {
  padding: 1px 5px;
  border-radius: 5px;
  background: var(--surface-3);
  font: var(--text-mono-s);
}
.markdown :deep(pre) {
  overflow-x: auto;
  padding: var(--space-3);
  border-radius: var(--radius-sm);
  background: var(--surface-2);
}
.markdown :deep(a) {
  color: var(--accent-text);
}
.dock {
  position: sticky;
  /* On phones the tab bar covers the bottom edge. */
  bottom: calc(var(--tabbar-height) + env(safe-area-inset-bottom) + var(--space-2));
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  margin-top: auto;
}
@media (min-width: 900px) {
  .dock {
    bottom: var(--space-4);
  }
}
.answer {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-2);
  padding: 10px 10px 10px var(--space-4);
  border-radius: var(--radius-lg);
  background: var(--accent-soft);
  color: var(--accent-text);
  font: 550 14px/20px var(--font-sans);
}
.read-only {
  flex-direction: row;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  padding: 10px 10px 10px var(--space-4);
  border: 1px solid var(--line);
  border-radius: var(--radius-lg);
  background: var(--surface);
  box-shadow: var(--shadow-1);
  color: var(--ink-2);
  font: 450 14px/20px var(--font-sans);
}
.quick {
  display: flex;
  gap: var(--space-2);
}
.composer {
  display: flex;
  align-items: flex-end;
  gap: var(--space-2);
  padding: var(--space-2) var(--space-2) var(--space-2) var(--space-4);
  border: 1px solid var(--line-strong);
  border-radius: 22px;
  background: var(--surface);
  box-shadow: var(--shadow-2);
}
.composer:focus-within {
  outline: var(--focus-ring);
}
textarea {
  flex-grow: 1;
  /* The control height, so a one-line draft is centred on the send button and the button stays at the bottom edge
     when the draft grows. */
  min-height: var(--target);
  max-height: 200px;
  padding: 11px 0;
  border: 0;
  outline: 0;
  resize: none;
  background: transparent;
  color: var(--ink);
  font: 400 16px/22px var(--font-sans);
  field-sizing: content;
}
</style>
