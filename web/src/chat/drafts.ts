/** Unsent composer text per conversation (`sessionStorage`, so it lasts as long as the tab); cleared on sign-out. */
const prefix = 'marshal.draft.'

export function readDraft(conversationId: string | null): string {
  try {
    return sessionStorage.getItem(prefix + (conversationId ?? 'new')) ?? ''
  } catch {
    return ''
  }
}

export function writeDraft(conversationId: string | null, text: string): void {
  try {
    if (text) sessionStorage.setItem(prefix + (conversationId ?? 'new'), text)
    else sessionStorage.removeItem(prefix + (conversationId ?? 'new'))
  } catch {
    // Without storage the draft lives only as long as the view.
  }
}

export function clearDrafts(): void {
  try {
    for (const key of Object.keys(sessionStorage)) if (key.startsWith(prefix)) sessionStorage.removeItem(key)
  } catch {
    // Nothing was stored.
  }
}
