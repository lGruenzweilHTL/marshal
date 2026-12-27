/** Stops the page behind open dialogs from scrolling; counted, so it stays until the last one closes. */
let locks = 0

export function lockScroll(): () => void {
  if (locks++ === 0) document.documentElement.style.overflow = 'hidden'
  let held = true
  return () => {
    if (!held) return
    held = false
    if (--locks === 0) document.documentElement.style.overflow = ''
  }
}
