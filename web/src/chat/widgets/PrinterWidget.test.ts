import { flushPromises, mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import PrinterWidget from './PrinterWidget.vue'
import { FakeServer } from '../../testing/fakeServer'
import { printerState } from '../../testing/fixtures'
import { me, mountOptions } from '../../testing/mountApp'

describe('PrinterWidget', () => {
  it('keeps the state of the turn and says so when the refresh fails', async () => {
    const fake = new FakeServer().on('GET', '/api/v1/me', 200, me).antiforgery('x').on('GET', '/api/v1/printers/voron', 503, undefined)
    const mounted = await mountOptions(fake, '/chat')
    const wrapper = mount(PrinterWidget, { ...mounted.options, props: { data: { printer: 'voron', state: printerState() } } })
    await flushPromises()

    expect(wrapper.text()).toContain('voron')
    expect(wrapper.get('[data-test="refresh-failed"]').text()).toContain('could not be refreshed')
  })
})
