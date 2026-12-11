import { defineConfig, loadEnv } from 'vite'
import react from '@vitejs/plugin-react'
import { VitePWA } from 'vite-plugin-pwa'

/**
 * The iPhone app build (`npm run build:ios`, mode "ios") runs at
 * capacitor://localhost, so every server address must be a full https address,
 * and a missing one should stop the build rather than ship an app that can't
 * reach the server. Values come from web/.env.ios (see .env.ios.example).
 */
function checkIosEnv(mode: string) {
  const env = loadEnv(mode, process.cwd(), 'VITE_')
  const missing = ['VITE_API_BASE_URL', 'VITE_PROXY_URL', 'VITE_AUTH0_DOMAIN', 'VITE_AUTH0_CLIENT_ID', 'VITE_AUTH0_AUDIENCE']
    .filter(key => !env[key]?.trim())
  if (missing.length) {
    throw new Error(`The iPhone app build needs ${missing.join(', ')}. Copy web/.env.ios.example to web/.env.ios and fill it in.`)
  }
  for (const key of ['VITE_API_BASE_URL', 'VITE_PROXY_URL']) {
    if (!env[key].startsWith('https://')) {
      throw new Error(`${key} must be the server's full https address for the iPhone app, for example https://example.com`)
    }
  }
}

export default defineConfig(({ command, mode }) => {
  const isIosApp = mode === 'ios'
  if (isIosApp && command === 'build') checkIosEnv(mode)

  return {
  // Builds drop console.log/info/debug (they can show account details in a
  // shared browser); console.warn and console.error stay.
  esbuild: command === 'build'
    ? { pure: ['console.log', 'console.info', 'console.debug'] }
    : undefined,
  plugins: [
    react(),
    // The iPhone app ships its files inside the app, so it has no use for the
    // website's offline service worker (and iOS doesn't run one there).
    !isIosApp && VitePWA({
      registerType: 'autoUpdate',
      includeAssets: ['icon.svg', 'apple-touch-icon.png', 'favicon-32.png'],
      manifest: {
        name: 'Collections Ultimate',
        short_name: 'Collections',
        description: 'Catalogue, organise and verify your household library.',
        theme_color: '#1e293b',
        background_color: '#f8fafc',
        display: 'standalone',
        orientation: 'any',
        start_url: '/',
        scope: '/',
        icons: [
          { src: 'pwa-192.png', sizes: '192x192', type: 'image/png' },
          { src: 'pwa-512.png', sizes: '512x512', type: 'image/png' },
          { src: 'pwa-512-maskable.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
        ],
      },
      workbox: {
        globPatterns: ['**/*.{js,css,html,svg,png,woff2}'],

        // The API is same-origin in production (Caddy serves the SPA and proxies
        // /api on one domain), so the SPA navigation fallback would otherwise
        // swallow API routes and hand back index.html on a cold start.
        navigateFallback: 'index.html',
        navigateFallbackDenylist: [/^\/api/, /^\/proxy/, /^\/uploads/, /^\/health/],

        // Deliberately NO runtime caching of /api. This app is multi-tenant and
        // Auth0-authenticated: a cached response served to a different account,
        // household, or after a role change is a data-disclosure bug, not a stale
        // read. Real offline data is the job of the sync layer (local SQLite in
        // the native client), not of an opportunistic HTTP cache.
        // This service worker caches the app SHELL only.
        runtimeCaching: [],

        cleanupOutdatedCaches: true,
      },
      devOptions: {
        // Keep the service worker out of `npm run dev`; a stale precache during
        // development is a confusing way to lose an afternoon.
        enabled: false,
      },
    }),
  ],
  server: {
    port: 5173,
    open: true
  }
  }
})
