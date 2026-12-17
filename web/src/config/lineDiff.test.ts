import { describe, expect, it } from 'vitest'
import { lineDiff } from './lineDiff'

describe('lineDiff', () => {
  it('marks only lines the other side does not have', () => {
    const { before, after } = lineDiff('a\nb\nc', 'a\nB\nc\nd')

    expect(before.map((line) => line.changed)).toEqual([false, true, false])
    expect(after.map((line) => line.changed)).toEqual([false, true, false, true])
  })

  it('stays fast for large files and keeps the equal lines around the change', () => {
    const block = (prefix: string) => Array.from({ length: 20_000 }, (_, index) => `${prefix}${index}`).join('\n')

    const { before, after } = lineDiff(`first\n${block('a')}\nlast`, `first\n${block('b')}\nlast`)

    expect(before.filter((line) => line.changed)).toHaveLength(20_000)
    expect([after[0], after.at(-1)]).toEqual([{ text: 'first', changed: false }, { text: 'last', changed: false }])
  })

  it('marks nothing for equal texts', () => {
    const { before, after } = lineDiff('x\ny', 'x\ny')

    expect([...before, ...after].some((line) => line.changed)).toBe(false)
  })
})
