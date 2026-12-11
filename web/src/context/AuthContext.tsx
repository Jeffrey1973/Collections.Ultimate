import React, { createContext, useContext, useState, useEffect, useCallback } from 'react';
import { isNativeApp } from '../native/platform';

// ── Types ──────────────────────────────────────────────────────────────────────

interface AuthHousehold {
  id: string;
  role: string;
}

interface AuthUser {
  accountId: string;
  displayName: string;
  firstName: string | null;
  lastName: string | null;
  email: string | null;
  households: AuthHousehold[];
}

interface AuthContextValue {
  /** Current authenticated user (null if not logged in) */
  user: AuthUser | null;
  /** True while checking auth state */
  isLoading: boolean;
  /** True if Auth0 is configured and user is authenticated */
  isAuthenticated: boolean;
  /** True if user needs to complete their profile (no first/last name) */
  needsProfileCompletion: boolean;
  /** Hide the name prompt until the next visit */
  skipProfileCompletion: () => void;
  /** Update user profile after completing profile form */
  updateUserProfile: (firstName: string, lastName: string, displayName: string) => void;
  /** Trigger Auth0 login redirect */
  login: () => void;
  /** Trigger Auth0 signup redirect (opens registration screen) */
  signup: () => void;
  /** Trigger Auth0 logout */
  logout: () => void;
  /** Get a valid access token for API calls */
  getAccessToken: () => Promise<string | null>;
  /** A message to show on the sign-in page when signing in didn't work */
  loginError: string | null;
}

const AuthContext = createContext<AuthContextValue>({
  user: null,
  isLoading: true,
  isAuthenticated: false,
  needsProfileCompletion: false,
  updateUserProfile: () => {},
  skipProfileCompletion: () => {},
  login: () => {},
  signup: () => {},
  logout: () => {},
  getAccessToken: async () => null,
  loginError: null,
});

export const useAuth = () => useContext(AuthContext);

// ── Auth0 config from env ──────────────────────────────────────────────────────

const AUTH0_DOMAIN = import.meta.env.VITE_AUTH0_DOMAIN || '';
const AUTH0_CLIENT_ID = import.meta.env.VITE_AUTH0_CLIENT_ID || '';
const AUTH0_AUDIENCE = import.meta.env.VITE_AUTH0_AUDIENCE || '';
const AUTH0_ENABLED = !!(AUTH0_DOMAIN && AUTH0_CLIENT_ID);
const PROFILE_SKIP_KEY = 'cu.profilePromptSkipped';

/** A readable reason for a failed sign-in, using the server's own words where it gave some. */
function loginFailureMessage(status: number, body: string): string {
  try {
    const data = JSON.parse(body);
    const message = data?.message ?? data?.error ?? data?.detail;
    if (typeof message === 'string' && message.trim()) return message.trim();
  } catch {
    // Not JSON: fall through to the general message.
  }
  if (status === 409) return 'An account already uses this email. Sign in with the method you used before.';
  return "We couldn't sign you in. Please try again.";
}

// We'll lazy-load the Auth0 SPA SDK to avoid bundling it when auth isn't configured.
// The promise is kept so two callers at once share one client.
let auth0ClientPromise: Promise<any> | null = null;

/** Sign-in helpers for the iPhone app, loaded only there. */
const loadNativeAuth = () => import('../native/nativeAuth');

async function createAuth0Client() {
  const { Auth0Client } = await import('@auth0/auth0-spa-js');
  const native = isNativeApp ? await loadNativeAuth() : null;
  return new Auth0Client({
    domain: AUTH0_DOMAIN,
    clientId: AUTH0_CLIENT_ID,
    authorizationParams: {
      redirect_uri: native ? await native.nativeCallbackUrl(AUTH0_DOMAIN) : window.location.origin,
      audience: AUTH0_AUDIENCE,
      // The app can't renew a session in a hidden frame the way a browser does,
      // so it keeps a refresh token instead (offline_access asks Auth0 for one).
      scope: native ? 'openid profile email offline_access' : 'openid profile email',
    },
    cacheLocation: 'localstorage',
    useRefreshTokens: !!native,
    useRefreshTokensFallback: false,
  });
}

async function getAuth0Client() {
  if (!AUTH0_ENABLED) return null;
  auth0ClientPromise ??= createAuth0Client().catch((err) => {
    auth0ClientPromise = null;
    throw err;
  });
  return auth0ClientPromise;
}

/** Login options that open Auth0 in the in-app Safari sheet when running as the iPhone app. */
async function nativeOpenUrl(): Promise<{ openUrl?: (url: string) => Promise<void> }> {
  if (!isNativeApp) return {};
  const { openInAppBrowser } = await loadNativeAuth();
  return { openUrl: openInAppBrowser };
}

// ── Provider ───────────────────────────────────────────────────────────────────

const API_BASE = import.meta.env.VITE_API_BASE_URL || 'http://localhost:5259';

export const AuthProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [user, setUser] = useState<AuthUser | null>(null);
  const [loginError, setLoginError] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(true);

  // On mount: handle redirect callback + check existing session
  useEffect(() => {
    if (!AUTH0_ENABLED) {
      setIsLoading(false);
      return;
    }

    // Guard against StrictMode double-invocation
    let cancelled = false;
    let stopListening: (() => void) | null = null;

    /** Signs in to our own server with the Auth0 session, if there is one. */
    const syncAccount = async (client: any) => {
      const isAuth = await client.isAuthenticated();
      console.log('[Auth] isAuthenticated:', isAuth);
      if (!isAuth) return;
      let token: string;
      try {
        token = await client.getTokenSilently();
      } catch (err: any) {
        // An expired session means "signed out", not a connection problem
        if (['login_required', 'missing_refresh_token', 'invalid_grant'].includes(err?.error)) return;
        throw err;
      }
      console.log('[Auth] Got token, calling /api/auth/login...');
      // Call our login endpoint to sync account
      const res = await fetch(`${API_BASE}/api/auth/login`, {
        method: 'POST',
        headers: {
          Authorization: `Bearer ${token}`,
          'Content-Type': 'application/json',
        },
      });
      console.log('[Auth] /api/auth/login response:', res.status, res.statusText);
      if (cancelled) return;
      if (res.ok) {
        const data = await res.json();
        setLoginError(null);
        setUser({
          accountId: data.accountId,
          displayName: data.displayName,
          firstName: data.firstName ?? null,
          lastName: data.lastName ?? null,
          email: data.email,
          households: data.households,
        });
      } else {
        const text = await res.text();
        console.error('[Auth] Login failed:', res.status);
        setLoginError(loginFailureMessage(res.status, text));
      }
    };

    /** In the iPhone app, Auth0 hands the sign-in back by opening the app's own address. */
    const listenForNativeCallback = async (client: any) => {
      const native = await loadNativeAuth();
      const callbackUrl = await native.nativeCallbackUrl(AUTH0_DOMAIN);
      const stop = await native.onAppUrlOpen(async (url) => {
        if (!url.startsWith(callbackUrl)) return;
        const params = new URL(url).searchParams;
        try {
          if (params.has('error')) {
            setLoginError(
              params.get('error') === 'access_denied'
                ? 'Sign-in was cancelled or not allowed. Please try again.'
                : "We couldn't sign you in. Please try again."
            );
          } else if (params.has('code') && params.has('state')) {
            setIsLoading(true);
            await client.handleRedirectCallback(url);
            await syncAccount(client);
          }
          // Otherwise it's the return from signing out: nothing to do but close the sheet.
        } catch (err) {
          console.error('[Auth] Sign-in callback error:', err);
          if (!cancelled) setLoginError("We couldn't sign you in. Please try again.");
        } finally {
          if (!cancelled) setIsLoading(false);
          await native.closeInAppBrowser();
        }
      });
      if (cancelled) stop();
      else stopListening = stop;
    };

    const init = async () => {
      try {
        const client = await getAuth0Client();
        if (!client || cancelled) { setIsLoading(false); return; }

        // Handle Auth0 error responses
        const params = new URLSearchParams(window.location.search);
        if (params.has('error')) {
          console.error('[Auth] Auth0 error:', params.get('error'));
          setLoginError(
            params.get('error') === 'access_denied'
              ? 'Sign-in was cancelled or not allowed. Please try again.'
              : "We couldn't sign you in. Please try again."
          );
          window.history.replaceState({}, '', window.location.pathname);
        }

        // Handle redirect callback (only if code+state are still in the URL)
        if (params.has('code') && params.has('state')) {
          console.log('[Auth] Handling redirect callback...');
          try {
            await client.handleRedirectCallback();
            console.log('[Auth] Redirect callback handled');
          } catch (cbErr: any) {
            // "Invalid state" means the callback was already processed (StrictMode re-run)
            console.warn('[Auth] handleRedirectCallback error (may be StrictMode re-run):', cbErr.message);
          }
          // Always clear the URL params so we don't try again
          window.history.replaceState({}, '', window.location.pathname);
        }

        if (isNativeApp) await listenForNativeCallback(client);
        if (cancelled) return;

        await syncAccount(client);
      } catch (err) {
        console.error('[Auth] Auth init error:', err);
        if (!cancelled) {
          setLoginError("We couldn't reach Collections Ultimate to sign you in. Check your internet connection and try again.");
        }
      } finally {
        if (!cancelled) setIsLoading(false);
      }
    };

    init();

    return () => {
      cancelled = true;
      stopListening?.();
    };
  }, []);

  const login = useCallback(async () => {
    try {
      const client = await getAuth0Client();
      if (client) {
        await client.loginWithRedirect(await nativeOpenUrl());
      } else {
        console.warn('[Auth] No client returned');
      }
    } catch (err) {
      console.error('[Auth] login() error:', err);
    }
  }, []);

  const signup = useCallback(async () => {
    try {
      const client = await getAuth0Client();
      if (client) {
        await client.loginWithRedirect({
          authorizationParams: { screen_hint: 'signup' },
          ...(await nativeOpenUrl()),
        });
      }
    } catch (err) {
      console.error('[Auth] signup() error:', err);
    }
  }, []);

  const logout = useCallback(async () => {
    const client = await getAuth0Client();
    if (client) {
      if (isNativeApp) {
        const native = await loadNativeAuth();
        await client.logout({
          logoutParams: { returnTo: await native.nativeCallbackUrl(AUTH0_DOMAIN) },
          openUrl: native.openInAppBrowser,
        });
      } else {
        await client.logout({ logoutParams: { returnTo: window.location.origin } });
      }
    }
    setUser(null);
  }, []);

  const getAccessToken = useCallback(async (): Promise<string | null> => {
    const client = await getAuth0Client();
    if (!client) return null;
    try {
      return await client.getTokenSilently();
    } catch {
      return null;
    }
  }, []);

  const updateUserProfile = useCallback((firstName: string, lastName: string, displayName: string) => {
    setUser(prev => prev ? { ...prev, firstName, lastName, displayName } : prev);
  }, []);

  // Only a first name is needed so family members can tell who is who; the
  // person can skip the prompt, and it comes back on their next visit.
  const [profileSkipped, setProfileSkipped] = useState(
    () => sessionStorage.getItem(PROFILE_SKIP_KEY) === '1'
  );
  const skipProfileCompletion = useCallback(() => {
    sessionStorage.setItem(PROFILE_SKIP_KEY, '1');
    setProfileSkipped(true);
  }, []);

  const needsProfileCompletion = !!user && !user.firstName?.trim() && !profileSkipped;

  const value: AuthContextValue = {
    user,
    isLoading,
    isAuthenticated: !!user,
    needsProfileCompletion,
    updateUserProfile,
    skipProfileCompletion,
    login,
    signup,
    logout,
    getAccessToken,
    loginError,
  };

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
};

export default AuthContext;
