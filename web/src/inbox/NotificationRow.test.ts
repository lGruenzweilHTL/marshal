import { mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import NotificationRow from './NotificationRow.vue'
import { FakeServer } from '../testing/fakeServer'
import { notificationEntry } from '../testing/fixtures'
import { mountOptions } from '../testing/mountApp'

describe('NotificationRow', () => {
  afterEach(() => vi.useRealTimers())

  async function row(createdAt: string) {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date('2026-10-20T12:00:00Z'))
    const { options } = await mountOptions(new FakeServer(), '/login')
    return mount(NotificationRow, { ...options, props: { notification: notificationEntry({ createdAt }) } }).text()
  }

  it('shows only the time for today', async () => {
    expect(await row('2026-10-20T08:00:00Z')).not.toContain('2026')
  })

  it('shows the date of an older item', async () => {
    expect(await row('2026-10-12T08:00:00Z')).toContain('Oct 12, 2026')
  })
})
