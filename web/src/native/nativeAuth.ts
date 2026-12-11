/**
 * Sign-in inside the iPhone app.
 *
 * The app's page runs at capacitor://localhost, which Auth0 can't redirect back
 * to. So the app opens Auth0's sign-in page in an in-app Safari sheet, and Auth0
 * sends the person back to the app through its own URL scheme (registered in
 * ios/App/App/Info.plist). This follows Auth0's guide for Capacitor apps.
 */
import { App } from '@capacitor/app'
import { Browser } from '@capacitor/browser'

let callbackUrlPromise: Promise<string> | null = null

/** The address Auth0 returns to after sign-in and sign-out, built from the app's bundle id. */
export function nativeCallbackUrl(auth0Domain: string): Promise<string> {
  callbackUrlPromise ??= App.getInfo().then(({ id }) => `${id}://${auth0Domain}/capacitor/${id}/callback`)
  return callbackUrlPromise
}

/** Opens Auth0's page in the in-app Safari sheet. */
export async function openInAppBrowser(url: string): Promise<void> {
  await Browser.open({ url, windowName: '_self' })
}

/** Closes the Safari sheet once Auth0 has sent the person back. */
export async function closeInAppBrowser(): Promise<void> {
  try {
    await Browser.close()
  } catch {
    // Already closed
  }
}

/** Calls `handler` with each address that opens the app. Returns a function that stops listening. */
export async function onAppUrlOpen(handler: (url: string) => void): Promise<() => void> {
  const listener = await App.addListener('appUrlOpen', ({ url }) => handler(url))
  return () => { void listener.remove() }
}
