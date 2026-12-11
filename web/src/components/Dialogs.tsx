import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'

/**
 * In-app messages and confirmations, used in place of the browser's
 * alert() and confirm() pop-ups, which look out of place on a phone and
 * show the site's address in their title.
 */

export interface ConfirmOptions {
  title?: string
  message: string
  confirmLabel?: string
  cancelLabel?: string
  /** Shows the confirm button in red, for steps that remove something */
  danger?: boolean
}

interface DialogApi {
  /** Shows a short message at the bottom of the screen for a few seconds */
  notify: (message: string) => void
  /** Asks a yes-or-no question and resolves to true when the person confirms */
  confirm: (options: ConfirmOptions | string) => Promise<boolean>
}

const NOTICE_MS = 6000

// Used only if a component renders outside the provider, so nothing breaks.
const fallbackApi: DialogApi = {
  notify: (message) => window.alert(message),
  confirm: (options) =>
    Promise.resolve(window.confirm(typeof options === 'string' ? options : options.message)),
}

const DialogContext = createContext<DialogApi>(fallbackApi)

interface Notice {
  id: number
  message: string
}

interface PendingConfirm extends ConfirmOptions {
  resolve: (value: boolean) => void
}

export function DialogProvider({ children }: { children: ReactNode }) {
  const [notices, setNotices] = useState<Notice[]>([])
  const [pending, setPending] = useState<PendingConfirm | null>(null)
  const nextId = useRef(1)
  const timers = useRef(new Map<number, number>())
  const confirmButtonRef = useRef<HTMLButtonElement>(null)
  const dialogRef = useRef<HTMLDivElement>(null)

  const dismissNotice = useCallback((id: number) => {
    setNotices(current => current.filter(n => n.id !== id))
    const timer = timers.current.get(id)
    if (timer !== undefined) {
      window.clearTimeout(timer)
      timers.current.delete(id)
    }
  }, [])

  const notify = useCallback((message: string) => {
    const id = nextId.current++
    // Keep at most three on screen so a burst of failures doesn't cover the page
    setNotices(current => [...current.slice(-2), { id, message }])
    timers.current.set(id, window.setTimeout(() => dismissNotice(id), NOTICE_MS))
  }, [dismissNotice])

  const confirm = useCallback((options: ConfirmOptions | string) => {
    const opts = typeof options === 'string' ? { message: options } : options
    return new Promise<boolean>(resolve => {
      setPending(previous => {
        // Only one question at a time: an older one counts as "Cancel"
        previous?.resolve(false)
        return { ...opts, resolve }
      })
    })
  }, [])

  const answer = useCallback((value: boolean) => {
    setPending(current => {
      current?.resolve(value)
      return null
    })
  }, [])

  // While a question is open: the confirm button gets focus so Enter confirms,
  // Escape cancels, Tab stays inside the dialog, and focus goes back to where
  // it was when the dialog closes.
  const isOpen = pending !== null
  useEffect(() => {
    if (!isOpen) return
    const previouslyFocused = document.activeElement instanceof HTMLElement ? document.activeElement : null
    confirmButtonRef.current?.focus()

    function onKey(e: KeyboardEvent) {
      if (e.key === 'Escape') {
        answer(false)
        return
      }
      if (e.key !== 'Tab' || !dialogRef.current) return
      const buttons: HTMLElement[] = Array.from(dialogRef.current.querySelectorAll<HTMLElement>('button'))
      if (buttons.length === 0) return
      const first = buttons[0]
      const last = buttons[buttons.length - 1]
      const inside = dialogRef.current.contains(document.activeElement)
      if (e.shiftKey && (document.activeElement === first || !inside)) {
        e.preventDefault()
        last.focus()
      } else if (!e.shiftKey && (document.activeElement === last || !inside)) {
        e.preventDefault()
        first.focus()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => {
      window.removeEventListener('keydown', onKey)
      if (previouslyFocused && document.contains(previouslyFocused)) previouslyFocused.focus()
    }
  }, [isOpen, answer])

  useEffect(() => {
    const active = timers.current
    return () => {
      active.forEach(timer => window.clearTimeout(timer))
      active.clear()
    }
  }, [])

  const api = useMemo(() => ({ notify, confirm }), [notify, confirm])

  return (
    <DialogContext.Provider value={api}>
      {children}

      {pending && (
        <div className="app-dialog-overlay" onClick={() => answer(false)}>
          <div
            ref={dialogRef}
            className="app-dialog"
            role="alertdialog"
            aria-modal="true"
            // With no title, the question itself names the dialog for screen readers
            aria-labelledby={pending.title ? 'app-dialog-title' : 'app-dialog-message'}
            aria-describedby={pending.title ? 'app-dialog-message' : undefined}
            onClick={e => e.stopPropagation()}
          >
            {pending.title && <h2 id="app-dialog-title" className="app-dialog-title">{pending.title}</h2>}
            <p id="app-dialog-message" className="app-dialog-message">{pending.message}</p>
            <div className="app-dialog-actions">
              <button type="button" className="btn btn-secondary" onClick={() => answer(false)}>
                {pending.cancelLabel ?? 'Cancel'}
              </button>
              <button
                ref={confirmButtonRef}
                type="button"
                className={pending.danger ? 'btn btn-danger' : 'btn btn-primary'}
                onClick={() => answer(true)}
              >
                {pending.confirmLabel ?? 'OK'}
              </button>
            </div>
          </div>
        </div>
      )}

      <div className="app-notices" aria-live="polite">
        {notices.map(n => (
          <div key={n.id} className="app-notice" role="status">
            <span>{n.message}</span>
            <button
              type="button"
              className="app-notice-close"
              aria-label="Dismiss message"
              onClick={() => dismissNotice(n.id)}
            >
              ×
            </button>
          </div>
        ))}
      </div>
    </DialogContext.Provider>
  )
}

export function useDialogs(): DialogApi {
  return useContext(DialogContext)
}
