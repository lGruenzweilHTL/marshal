/** One line of a side-by-side diff; `changed` marks lines the other side does not have. */
export interface DiffLine {
  text: string
  changed: boolean
}

/** Comparing needs a table of changed lines × changed lines; above this size everything between the equal ends counts as changed. */
const maxCells = 4_000_000

/** Line diff (longest common subsequence) of two texts, as the two sides of a side-by-side view. */
export function lineDiff(before: string, after: string): { before: DiffLine[]; after: DiffLine[] } {
  const left = before.split('\n')
  const right = after.split('\n')
  const shorter = Math.min(left.length, right.length)
  let start = 0
  while (start < shorter && left[start] === right[start]) start++
  let end = 0
  while (end < shorter - start && left[left.length - 1 - end] === right[right.length - 1 - end]) end++

  const middle = compare(left.slice(start, left.length - end), right.slice(start, right.length - end))
  const same = (lines: string[]) => lines.map((text) => ({ text, changed: false }))
  const side = (lines: string[], changed: DiffLine[]) => [...same(lines.slice(0, start)), ...changed, ...same(lines.slice(lines.length - end))]
  return { before: side(left, middle.before), after: side(right, middle.after) }
}

function compare(a: string[], b: string[]): { before: DiffLine[]; after: DiffLine[] } {
  if (a.length * b.length > maxCells) {
    const all = (lines: string[]) => lines.map((text) => ({ text, changed: true }))
    return { before: all(a), after: all(b) }
  }

  const lengths = Array.from({ length: a.length + 1 }, () => new Array<number>(b.length + 1).fill(0))
  for (let i = a.length - 1; i >= 0; i--)
    for (let j = b.length - 1; j >= 0; j--)
      lengths[i]![j] = a[i] === b[j] ? lengths[i + 1]![j + 1]! + 1 : Math.max(lengths[i + 1]![j]!, lengths[i]![j + 1]!)

  const keptA = new Set<number>()
  const keptB = new Set<number>()
  for (let i = 0, j = 0; i < a.length && j < b.length; ) {
    if (a[i] === b[j]) {
      keptA.add(i++)
      keptB.add(j++)
    } else if (lengths[i + 1]![j]! >= lengths[i]![j + 1]!) i++
    else j++
  }
  return {
    before: a.map((text, index) => ({ text, changed: !keptA.has(index) })),
    after: b.map((text, index) => ({ text, changed: !keptB.has(index) })),
  }
}
