import { markRaw, reactive } from 'vue'
import type { Api, Schemas } from '../api/client'
import type { ApiError } from '../api/errors'
import { satelliteName } from '../format'
import { writeDraft, readDraft } from './drafts'
import { readEvents } from './sse'
import { applyTool, type ToolStep, type TurnArtifact, type TurnDelta, type TurnError, type TurnFinal, type TurnInputRequest, type TurnReasoning, type TurnStatus, type TurnApp, type TurnTool, type TurnWidget } from './turnEvents'

export interface Message {
  id: number
  role: 'user' | 'assistant'
  text: string
  /** Tool calls and status events of the turn, in order: the reply's timeline. */
  steps: ToolStep[]
  /** The model's reasoning (plain text); '' when there is none. */
  reasoning: string
  /** Whether the reasoning block is open: while reasoning streams, until the reply text starts. */
  reasoningOpen: boolean
  /** Some reasoning followed private content and was not kept. */
  reasoningWithheld?: boolean
  /** The reply ended at the model's output limit and is incomplete. */
  cutOff?: boolean
  /** Artifacts the turn showed: images inline, every other kind as a card. */
  artifacts: TurnArtifact[]
  /** Built-in widgets the turn showed (printer, music), live after a reload too. */
  widgets: TurnWidget[]
  /** MCP apps the turn showed, sandboxed; after a reload only while they can still be shown. */
  apps: TurnApp[]
  /** Input requests MCP servers sent during the reply, answered in the chat. */
  inputs: string[]
  /** A spoken user turn: the satellite (or area) it came from, '' when unknown. */
  spoken?: string
  /** The result of a background task this conversation handed off. */
  taskId?: string
  /** A turn that ended without a recorded reply. */
  noReply?: boolean
  /** The user stopped the reply; the text so far stays. */
  stopped?: boolean
  /** The run of the reply: rated with thumbs once the reply is complete. */
  runId?: string
  /** The stored rating of the reply's run. */
  rating?: Schemas['RunRating'] | null
}

type Entry = Schemas['ConversationDetail']['entries'][number]

/**
 * One conversation as the chat shows it. Threads live in the {@link ChatStore}, not in the view, so a streaming reply
 * goes on while the user is elsewhere.
 */
export interface Thread {
  conversationId: string | null
  /** The loaded conversation; null for a new chat. */
  conversation: Schemas['ConversationSummary'] | null
  messages: Message[]
  opening: 'idle' | 'loading' | 'notFound' | 'error'
  openError: ApiError | null
  busy: boolean
  /** The latest status text of the running turn. */
  live: string | null
  error: ApiError | null
  interrupted: boolean
  awaitingAnswer: boolean
  /** Text of the reply that just finished, announced to screen readers. */
  announcement: string
  /** Grows with every change of the reply, so the view can follow it. */
  version: number
  /** Grows with every completed turn. */
  completed: number
  /** Grows when an unsent message went back into the draft. */
  returned: number
  /** Shown by a view right now. */
  viewed: boolean
  /** A first turn that ended without telling the conversation's id: found again before the next one. */
  orphan: { text: string; since: number } | null
}

let nextId = 0

export function nextMessageId() {
  return nextId++
}

export function empty(): Pick<Message, 'steps' | 'artifacts' | 'widgets' | 'apps' | 'inputs' | 'reasoning' | 'reasoningOpen'> {
  return { steps: [], artifacts: [], widgets: [], apps: [], inputs: [], reasoning: '', reasoningOpen: false }
}

/** No event of the reply arrived yet: the only time "Thinking…" shows. */
function waiting(message: Message) {
  return !message.text && !message.reasoning && message.steps.length === 0 && message.artifacts.length === 0 && message.widgets.length === 0 && message.apps.length === 0 && message.inputs.length === 0
}

export function toMessages(entry: Entry): Message[] {
  if (entry.kind === 'backgroundResult') return [{ id: nextId++, role: 'assistant', text: entry.body, ...empty(), taskId: entry.taskId }]
  if (entry.kind !== 'turn') return []
  const turn = entry
  const result: Message[] = []
  if (turn.input) {
    const spoken = turn.inputMode === 'voice' ? (turn.satelliteId ? satelliteName(turn.satelliteId) : (turn.areaId ?? '')) : undefined
    result.push({ id: nextId++, role: 'user', text: turn.input, ...empty(), spoken })
  }
  result.push({
    id: nextId++,
    role: 'assistant',
    text: turn.reply ?? '',
    ...empty(),
    steps: turn.tools.map((step, index) => ({ kind: 'tool', id: `${turn.runId}-${index}`, ...step })),
    reasoning: turn.reasoning ?? '',
    reasoningWithheld: turn.reasoningWithheld,
    cutOff: turn.cutOff,
    artifacts: [...turn.artifacts],
    widgets: (turn.widgets ?? []).map((widget) => ({ kind: widget.kind, toolCallId: widget.callId, data: widget.data })),
    apps: (turn.apps ?? []).map((app) => ({ appId: app.appId, server: app.server, tool: app.tool, toolCallId: app.callId })),
    noReply: turn.reply === null,
    runId: turn.runId,
    rating: turn.rating ?? null,
  })
  return result
}

const titleLength = 80
/** How far the server's clock may be behind the browser's when a conversation is looked up by its first message. */
const clockSkew = 5 * 60_000

export function createChatStore(api: Api) {
  const retained = new Set<Thread>()
  const aborts = new WeakMap<Thread, AbortController>()
  /** The thread the user left while it was replying; the chat shows it again. */
  let left: Thread | null = null

  function newThread(conversationId: string | null = null): Thread {
    return reactive<Thread>({
      conversationId,
      conversation: null,
      messages: [],
      opening: 'idle',
      openError: null,
      busy: false,
      live: null,
      error: null,
      interrupted: false,
      awaitingAnswer: false,
      announcement: '',
      version: 0,
      completed: 0,
      returned: 0,
      viewed: false,
      orphan: null,
    }) as Thread
  }

  function show(thread: Thread) {
    thread.viewed = true
    if (left === thread) left = null
    if (!thread.busy) retained.delete(thread)
  }

  /** The view stops showing `thread`; a running reply goes on, and `comeBack` makes the next visit show it. */
  function leave(thread: Thread, comeBack: boolean) {
    thread.viewed = false
    if (comeBack) left = thread.busy ? thread : null
  }

  function find(conversationId: string): Thread | undefined {
    return [...retained].find((thread) => thread.conversationId === conversationId)
  }

  /** The server created the conversation at the start of the turn, but only `final` names it: find it by its title. */
  async function adopt(thread: Thread) {
    const orphan = thread.orphan
    thread.orphan = null
    if (thread.conversationId || !orphan) return
    const result = await api.call((client) => client.GET('/api/v1/conversations', { params: { query: { limit: 5 } } }))
    const found = result.data?.find(
      (item) => item.source === 'web' && item.canContinue && item.title === orphan.text.slice(0, titleLength) && Date.parse(item.createdAt) >= orphan.since - clockSkew,
    )
    if (found) thread.conversationId = found.id
  }

  /** The final event carries no run id: the stored conversation's newest turn is the reply just finished. */
  async function attachRun(thread: Thread, reply: Message, id: string) {
    const result = await api.call((client) => client.GET('/api/v1/conversations/{id}', { params: { path: { id } } }))
    const last = result.data?.entries.filter((entry) => entry.kind === 'turn').at(-1)
    if (last?.kind === 'turn' && thread.conversationId === id) reply.runId = last.runId
  }

  function finish(thread: Thread, abort: AbortController) {
    if (aborts.get(thread) !== abort) return
    aborts.delete(thread)
    thread.busy = false
    thread.live = null
    thread.version++
    // Seen by nobody yet: kept until a view shows it.
    if (thread.viewed) retained.delete(thread)
  }

  /** Ends the running reply; the text so far stays. */
  function stop(thread: Thread) {
    const abort = aborts.get(thread)
    if (!abort) return
    const reply = thread.messages.at(-1)
    if (reply?.role === 'assistant') {
      reply.stopped = true
      reply.reasoningOpen = false
      for (const step of reply.steps) if (step.kind === 'tool' && step.state === 'running') step.state = 'error'
    }
    if (!thread.conversationId) {
      const text = thread.messages.at(-2)?.text
      if (text) thread.orphan = { text, since: Date.now() }
    }
    finish(thread, abort)
    abort.abort()
  }

  async function send(thread: Thread, text: string) {
    if (!text || thread.busy) return
    const abort = markRaw(new AbortController())
    aborts.set(thread, abort)
    retained.add(thread)
    thread.busy = true
    thread.error = null
    thread.interrupted = false
    thread.awaitingAnswer = false
    thread.announcement = ''
    thread.messages.push({ id: nextId++, role: 'user', text, ...empty() })
    thread.messages.push({ id: nextId++, role: 'assistant', text: '', ...empty() })
    const reply = thread.messages.at(-1)!
    thread.version++
    const since = Date.now()

    await adopt(thread)
    if (abort.signal.aborted) return
    const result = await api.call((client) =>
      client.POST('/api/v1/conversation/turns', {
        body: { conversationId: thread.conversationId, text, inputMode: 'text', language: null, deviceId: null, satelliteId: null, areaId: null, haUserId: null, followupRef: null },
        parseAs: 'stream',
        signal: abort.signal,
      }),
    )
    let finalReceived = false
    try {
      if (result.error || !result.data) {
        // Nothing reached Marshal: take the turn back and return the text to the composer.
        if (abort.signal.aborted) return
        thread.messages.splice(-2, 2)
        if (!readDraft(thread.conversationId)) writeDraft(thread.conversationId, text)
        thread.returned++
        thread.error = result.error ?? { kind: 'unexpected', cause: 'empty stream' }
        return
      }
      let afterTool = false
      for await (const { event, data: payload } of readEvents(result.data as unknown as ReadableStream<Uint8Array>)) {
        if (abort.signal.aborted) break
        if (event === 'delta') {
          // The reasoning folds away when the reply text starts; the user can open it again.
          if (!reply.text) reply.reasoningOpen = false
          reply.text += (JSON.parse(payload) as TurnDelta).text
        } else if (event === 'reasoning') {
          if (!reply.reasoning && !reply.text) reply.reasoningOpen = true
          // A tool call ends one model call's reasoning; the next one starts a new paragraph, like reopened chats.
          if (afterTool && reply.reasoning) reply.reasoning += '\n\n'
          afterTool = false
          reply.reasoning += (JSON.parse(payload) as TurnReasoning).text
        } else if (event === 'tool') {
          afterTool = true
          applyTool(reply.steps, JSON.parse(payload) as TurnTool)
        } else if (event === 'status') {
          const status = (JSON.parse(payload) as TurnStatus).text
          thread.live = status
          reply.steps.push({ kind: 'status', text: status })
        } else if (event === 'artifact') reply.artifacts.push(JSON.parse(payload) as TurnArtifact)
        else if (event === 'widget') reply.widgets.push(JSON.parse(payload) as TurnWidget)
        else if (event === 'app') reply.apps.push(JSON.parse(payload) as TurnApp)
        else if (event === 'input_request') reply.inputs.push((JSON.parse(payload) as TurnInputRequest).id)
        else if (event === 'error') {
          const failed = JSON.parse(payload) as TurnError
          thread.error = { kind: 'problem', status: 500, code: failed.code, detail: failed.message, ...(failed.traceId ? { traceId: failed.traceId } : {}) }
          break
        } else if (event === 'final') {
          const final = JSON.parse(payload) as TurnFinal
          finalReceived = true
          reply.text = final.speech
          reply.cutOff = final.cutOff === true
          thread.conversationId = final.conversationId
          thread.awaitingAnswer = final.continueConversation
          thread.announcement = final.speech
          thread.completed++
          void attachRun(thread, reply, final.conversationId)
        }
        thread.version++
      }
    } catch (cause) {
      if (!abort.signal.aborted) {
        console.error(cause)
        thread.interrupted = true
      }
    } finally {
      if (!finalReceived && !abort.signal.aborted && !thread.conversationId && !result.error) thread.orphan = { text, since }
      finish(thread, abort)
    }
  }

  return { newThread, show, leave, find, left: () => left, send, stop }
}

export type ChatStore = ReturnType<typeof createChatStore>

const stores = new WeakMap<Api, ChatStore>()

/** The app's chat store: one per API session, so it outlives the views. */
export function chatStore(api: Api): ChatStore {
  let store = stores.get(api)
  if (!store) stores.set(api, (store = createChatStore(api)))
  return store
}
