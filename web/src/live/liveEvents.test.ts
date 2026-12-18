import { afterEach, describe, expect, it, vi } from 'vitest'
import { createLiveEvents, type EventSourceLike } from './liveEvents'

class FakeEventSource implements EventSourceLike {
  static opened: FakeEventSource[] = []
  readonly listeners = new Map<string, (event: MessageEvent<string>) => void>()
  closed = false
  readyState = 1
  constructor(readonly url: string) {
    FakeEventSource.opened.push(this)
  }
  addEventListener(type: string, listener: (event: MessageEvent<string>) => void) {
    this.listeners.set(type, listener)
  }
  close() {
    this.closed = true
  }
  fire(type: string) {
    this.listeners.get(type)?.(new MessageEvent(type))
  }
  emit(type: string, message: unknown) {
    this.listeners.get(type)?.(new MessageEvent(type, { data: JSON.stringify(message) }))
  }
}

describe('createLiveEvents', () => {
  it('delivers typed payloads of the subscribed event type', () => {
    FakeEventSource.opened = []
    const live = createLiveEvents('https://marshal.test', (url) => new FakeEventSource(url))
    const received: unknown[] = []

    live.on('runs', 'run.completed', (payload) => received.push(payload.outcome))
    const source = FakeEventSource.opened[0]!
    source.emit('run.completed', { topic: 'runs', type: 'run.completed', id: '1', payload: { runId: 'r', outcome: 'ok', cost: 0, endedAt: '' } })
    source.emit('run.started', { topic: 'runs', type: 'run.started', id: '2', payload: {} })

    expect(source.url).toBe('https://marshal.test/api/v1/events?topics=runs')
    expect(received).toEqual(['ok'])
  })

  it('shares one connection per topic set and closes it after the last unsubscribe', () => {
    FakeEventSource.opened = []
    const live = createLiveEvents('https://marshal.test', (url) => new FakeEventSource(url))

    const first = live.on('runs', 'run.completed', () => {})
    const second = live.on('runs', 'run.started', () => {})
    expect(FakeEventSource.opened).toHaveLength(1)

    first()
    expect(FakeEventSource.opened[0]!.closed).toBe(false)
    second()
    expect(FakeEventSource.opened[0]!.closed).toBe(true)
  })

  it('reports a reconnect after the connection dropped, not the first open', () => {
    FakeEventSource.opened = []
    const live = createLiveEvents('https://marshal.test', (url) => new FakeEventSource(url))
    let reconnects = 0
    live.on('conversations', 'conversation.result', () => {})
    const stop = live.onReconnect(() => reconnects++)
    const source = FakeEventSource.opened[0]!

    source.fire('open')
    expect(reconnects).toBe(0)
    source.fire('error')
    source.fire('open')
    expect(reconnects).toBe(1)

    stop()
    source.fire('error')
    source.fire('open')
    expect(reconnects).toBe(1)
  })
})

describe('createLiveEvents failure handling', () => {
  afterEach(() => vi.useRealTimers())

  it('skips a malformed message, logs it and keeps delivering', () => {
    FakeEventSource.opened = []
    const log = vi.spyOn(console, 'error').mockImplementation(() => {})
    const live = createLiveEvents('https://marshal.test', (url) => new FakeEventSource(url))
    const received: string[] = []
    live.on('runs', 'run.completed', (payload) => received.push(payload.outcome))
    const source = FakeEventSource.opened[0]!

    source.listeners.get('run.completed')!(new MessageEvent('run.completed', { data: '{oops' }))
    source.emit('run.completed', { topic: 'runs', type: 'run.completed', id: '1', payload: { runId: 'r', outcome: 'ok', cost: 0, endedAt: '' } })

    expect(received).toEqual(['ok'])
    expect(log).toHaveBeenCalledTimes(1)
    log.mockRestore()
  })

  it('pauses on a drop and recovers when the browser gave up: probe, backoff, new connection, reconnect callback', async () => {
    vi.useFakeTimers()
    FakeEventSource.opened = []
    const probe = vi.fn(() => Promise.resolve())
    const live = createLiveEvents('https://marshal.test', (url) => new FakeEventSource(url), { probe })
    let reconnects = 0
    live.on('runs', 'run.completed', () => {})
    live.onReconnect(() => reconnects++)
    const first = FakeEventSource.opened[0]!
    first.fire('open')
    expect(live.paused.value).toBe(false)

    first.readyState = 2
    first.fire('error')
    expect(live.paused.value).toBe(true)
    expect(FakeEventSource.opened).toHaveLength(1)

    await vi.advanceTimersByTimeAsync(999)
    expect(FakeEventSource.opened).toHaveLength(1)
    await vi.advanceTimersByTimeAsync(1)
    expect(probe).toHaveBeenCalledTimes(1)
    expect(first.closed).toBe(true)
    expect(FakeEventSource.opened).toHaveLength(2)
    expect(FakeEventSource.opened[1]!.url).toBe(first.url)

    // The second attempt fails too: the next wait is longer.
    const second = FakeEventSource.opened[1]!
    second.readyState = 2
    second.fire('error')
    await vi.advanceTimersByTimeAsync(1999)
    expect(FakeEventSource.opened).toHaveLength(2)
    await vi.advanceTimersByTimeAsync(1)
    expect(FakeEventSource.opened).toHaveLength(3)

    const third = FakeEventSource.opened[2]!
    third.fire('open')
    expect(live.paused.value).toBe(false)
    expect(reconnects).toBe(1)
  })

  it('stays paused but lets the browser retry while the connection is only connecting, and stops retrying after the last unsubscribe', async () => {
    vi.useFakeTimers()
    FakeEventSource.opened = []
    const live = createLiveEvents('https://marshal.test', (url) => new FakeEventSource(url))
    const off = live.on('runs', 'run.completed', () => {})
    const source = FakeEventSource.opened[0]!

    source.readyState = 0
    source.fire('error')
    expect(live.paused.value).toBe(true)
    await vi.advanceTimersByTimeAsync(60_000)
    expect(FakeEventSource.opened).toHaveLength(1)

    source.readyState = 2
    source.fire('error')
    off()
    await vi.advanceTimersByTimeAsync(60_000)
    expect(FakeEventSource.opened).toHaveLength(1)
    expect(live.paused.value).toBe(false)
  })
})
