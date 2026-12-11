import { Capacitor } from '@capacitor/core'

/** True inside the iPhone app, false in a web browser. */
export const isNativeApp = Capacitor.isNativePlatform()

/**
 * The website's own address, for links people share with others. Inside the
 * iPhone app the page itself runs at capacitor://localhost, which nobody else
 * can open, so the app uses the server's address instead (the website and the
 * API share one domain in production).
 */
export function webOrigin(): string {
  if (!isNativeApp) return window.location.origin
  const api = import.meta.env.VITE_API_BASE_URL
  return api ? new URL(api).origin : window.location.origin
}
