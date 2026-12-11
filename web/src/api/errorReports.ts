// Sends web app crashes to the server log, so problems people hit don't go unnoticed.

import { authFetch } from './backend'

const API_BASE_URL = import.meta.env.VITE_API_BASE_URL || 'http://localhost:5259'
const MAX_REPORTS_PER_PAGE_LOAD = 5

let sent = 0
const seen = new Set<string>()

/** The page address without anything private in it (invite tokens, search text). */
function safePath(): string {
  return window.location.pathname.replace(/^\/invite\/[^/]+/, '/invite/…')
}

/** Report one crash. Never throws, and stops after a few reports so a loop can't flood the server. */
export function reportClientError(kind: string, error: unknown): void {
  try {
    const err = error instanceof Error ? error : new Error(String(error))
    const key = `${kind}:${err.message}`
    if (sent >= MAX_REPORTS_PER_PAGE_LOAD || seen.has(key)) return
    seen.add(key)
    sent++

    void authFetch(`${API_BASE_URL}/api/client-errors`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        kind,
        message: err.message.slice(0, 500),
        stack: (err.stack ?? '').slice(0, 4000),
        path: safePath(),
      }),
      keepalive: true,
    }).catch(() => { /* reporting is best effort */ })
  } catch {
    // Reporting must never cause a second crash.
  }
}

/** Catch errors that happen outside React's rendering (event handlers, promises). */
export function installGlobalErrorReporting(): void {
  window.addEventListener('error', (event) => reportClientError('error', event.error ?? event.message))
  window.addEventListener('unhandledrejection', (event) => reportClientError('promise', event.reason))
}
