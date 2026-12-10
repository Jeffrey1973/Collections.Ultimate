/** Shared details for the public privacy, terms and support pages. */

/** Set VITE_SUPPORT_EMAIL at build time. The pages hide the email line when it is empty. */
export const SUPPORT_EMAIL: string = (import.meta.env.VITE_SUPPORT_EMAIL ?? '').trim()

export const APP_NAME = 'Collections Ultimate'

/** Change this date whenever the wording of the privacy policy or terms changes. */
export const LAST_UPDATED = 'December 10, 2026'
