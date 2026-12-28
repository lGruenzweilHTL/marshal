/** `gone`: decided elsewhere, or the task no longer waits for it. */
export type TicketResult = 'approved' | 'rejected' | 'expired' | 'gone'

/** What happened, as a catalog key (also the toast of the views that show tickets). */
export const ticketMessages: Record<TicketResult, string> = {
  approved: 'inbox.ticket.approved',
  rejected: 'inbox.ticket.rejected',
  expired: 'inbox.ticket.expiredResult',
  gone: 'inbox.ticket.goneResult',
}
