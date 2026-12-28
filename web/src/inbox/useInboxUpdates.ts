import { useLiveEvent, useLiveReconnect } from '../live/liveEvents'

/** What of the Inbox may have changed: approvals and input requests (`waiting`), or what jobs and runs produce. */
export interface InboxUpdates {
  /** Approvals and input requests. */
  waiting(): void
  /** Proposals, skill proposals and suggestions. */
  proposed(): void
  notifications(): void
}

/**
 * Calls the refreshers when the live stream suggests a change, and all of them after a reconnect. There are no topics
 * for approvals, input requests, proposals or suggestions: each of them is announced by a notification, a task that
 * waits or a run that ended.
 */
export function useInboxUpdates(updates: InboxUpdates) {
  const all = () => {
    updates.waiting()
    updates.proposed()
    updates.notifications()
  }
  useLiveEvent('notifications', 'notification.created', all)
  useLiveEvent('notifications', 'notification.updated', () => updates.notifications())
  useLiveEvent('tasks', 'task.changed', () => updates.waiting())
  useLiveEvent('runs', 'run.completed', () => {
    updates.waiting()
    updates.proposed()
  })
  useLiveReconnect(all)
}
