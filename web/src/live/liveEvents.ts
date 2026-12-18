import { inject, onBeforeUnmount, shallowRef, type InjectionKey, type Ref } from 'vue'
import type { LiveEventMap, LiveEventType, LiveMessage } from './events'

/** Subscriptions to live events; all views of a tab share one server-sent event connection. */
export interface LiveEvents {
  /** Calls `handler` for each `type` event on `topic`; returns the unsubscribe function. */
  on<T extends LiveEventType>(topic: string, type: T, handler: (payload: LiveEventMap[T]) => void): () => void
  /**
   * Calls `handler` each time the connection opens again after it dropped, so a view can reload what it may have
   * missed in the gap; returns the unsubscribe function.
   */
  onReconnect(handler: () => void): () => void
  /** True from a dropped connection until it is open again: the views may show stale data meanwhile. */
  readonly paused: Readonly<Ref<boolean>>
}

/** The part of `EventSource` the live connection uses. */
export interface EventSourceLike {
  /** 0 connecting, 1 open, 2 closed: the browser retries by itself only while it is not closed. */
  readonly readyState: number
  addEventListener(type: string, listener: (event: MessageEvent<string>) => void): void
  close(): void
}

/** Seconds the connection waits before it opens again after the browser gave up; the last one repeats. */
const retryDelays = [1000, 2000, 5000, 10_000, 30_000]
const closed = 2

export interface LiveOptions {
  /** Checks the session before a new attempt (an expired session answers 401 and goes to the sign-in flow). */
  probe?: () => Promise<unknown>
  /** Waits in milliseconds between attempts, the last repeating. */
  delays?: number[]
}

interface Subscription {
  topic: string
  type: string
  handler: (payload: never) => void
}

/**
 * Live events over one `EventSource` for the union of subscribed topics. The connection reopens when the topic set
 * changes and closes with the last subscription. `EventSource` reconnects by itself after network errors; when it gives
 * up (readyState closed, for example after a 5xx answer) a new connection opens after a growing pause, and
 * {@link LiveEvents.paused} tells the UI meanwhile.
 */
export function createLiveEvents(
  baseUrl: string,
  open: (url: string) => EventSourceLike = (url) => new EventSource(url, { withCredentials: true }),
  options: LiveOptions = {},
): LiveEvents {
  const delays = options.delays ?? retryDelays
  const paused = shallowRef(false)
  let attempt = 0
  let timer: ReturnType<typeof setTimeout> | undefined
  const subscriptions = new Set<Subscription>()
  let source: EventSourceLike | null = null
  let topics = ''
  const listened = new Set<string>()
  const reconnected = new Set<() => void>()

  function dispatch(event: MessageEvent<string>) {
    let message: LiveMessage
    try {
      message = JSON.parse(event.data) as LiveMessage
    } catch (cause) {
      console.error('A live event could not be read', cause)
      return
    }
    for (const subscription of subscriptions)
      if (subscription.topic === message.topic && subscription.type === message.type) (subscription.handler as (payload: unknown) => void)(message.payload)
  }

  function watchDrops(watched: EventSourceLike, dropped = false) {
    watched.addEventListener('error', () => {
      dropped = true
      paused.value = true
      if (watched.readyState === closed && watched === source) scheduleRetry()
    })
    watched.addEventListener('open', () => {
      attempt = 0
      paused.value = false
      if (!dropped) return
      dropped = false
      for (const handler of [...reconnected]) handler()
    })
  }

  function scheduleRetry() {
    clearTimeout(timer)
    const wait = delays[Math.min(attempt, delays.length - 1)]!
    attempt++
    timer = setTimeout(() => void retry(), wait)
  }

  async function retry() {
    try {
      await options.probe?.()
    } catch (cause) {
      console.error('The session check before reconnecting failed', cause)
    }
    if (subscriptions.size === 0) return
    source?.close()
    source = null
    topics = ''
    reconnect(true)
  }

  function reconnect(dropped = false) {
    const wanted = [...new Set([...subscriptions].map((subscription) => subscription.topic))].sort().join(',')
    const types = new Set([...subscriptions].map((subscription) => subscription.type))
    if (wanted !== topics) {
      source?.close()
      source = wanted ? open(`${baseUrl}/api/v1/events?topics=${encodeURIComponent(wanted)}`) : null
      topics = wanted
      listened.clear()
      if (source) watchDrops(source, dropped)
      else {
        clearTimeout(timer)
        attempt = 0
        paused.value = false
      }
    }
    for (const type of types) {
      if (source && !listened.has(type)) {
        source.addEventListener(type, dispatch)
        listened.add(type)
      }
    }
  }

  return {
    on(topic, type, handler) {
      const subscription: Subscription = { topic, type, handler: handler as (payload: never) => void }
      subscriptions.add(subscription)
      reconnect()
      return () => {
        subscriptions.delete(subscription)
        reconnect()
      }
    },
    onReconnect(handler) {
      reconnected.add(handler)
      return () => reconnected.delete(handler)
    },
    paused,
  }
}

export const liveKey: InjectionKey<LiveEvents> = Symbol('live')

/** Subscribes for the lifetime of the calling component. */
export function useLiveEvent<T extends LiveEventType>(topic: string, type: T, handler: (payload: LiveEventMap[T]) => void) {
  const live = inject(liveKey)
  if (!live) throw new Error('No live events provided.')
  onBeforeUnmount(live.on(topic, type, handler))
}

/** Calls `handler` when the live stream reconnected, for the lifetime of the calling component. */
export function useLiveReconnect(handler: () => void) {
  const live = inject(liveKey)
  if (!live) throw new Error('No live events provided.')
  const stop = live.onReconnect(handler)
  onBeforeUnmount(() => {
    stop()
  })
}

/** The app's live-update stream (for subscriptions outside a component's lifetime, such as the Inbox badge). */
export function useLiveEvents(): LiveEvents | undefined {
  return inject(liveKey, undefined)
}
