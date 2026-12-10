import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useAuth } from '../context/AuthContext'
import { acceptInvite, getInvite, type InvitePreview } from '../api/backend'
import { LegalLinks } from './legal/LegalLayout'
import { APP_NAME } from './legal/site'

/** Where a link waits while the person signs in (Auth0 returns to the home page, not here). */
export const PENDING_INVITE_KEY = 'pendingInvite'

const TOKEN_PATTERN = /^[A-Za-z0-9_-]{43}$/

type State =
  | { kind: 'loading' }
  | { kind: 'signedOut' }
  | { kind: 'ready'; invite: InvitePreview }
  | { kind: 'joining'; invite: InvitePreview }
  | { kind: 'problem'; message: string }

function roleText(role: string) {
  return role === 'ReadOnly' ? 'browse the books' : 'add and edit books'
}

/**
 * Public page for /invite/:token. Signed out: keeps the link and offers sign in or sign up.
 * Signed in: shows which household it's for and joins on a tap.
 */
export default function InvitePage() {
  const { token = '' } = useParams()
  const { user, isAuthenticated, isLoading, login, signup } = useAuth()
  const [state, setState] = useState<State>({ kind: 'loading' })

  useEffect(() => {
    if (!TOKEN_PATTERN.test(token)) {
      localStorage.removeItem(PENDING_INVITE_KEY)
      setState({ kind: 'problem', message: "This invite link isn't complete. Ask for the link again." })
      return
    }
    if (isLoading) return
    if (!isAuthenticated || !user) {
      localStorage.setItem(PENDING_INVITE_KEY, token)
      setState({ kind: 'signedOut' })
      return
    }

    let cancelled = false
    getInvite(token)
      .then((invite) => {
        if (cancelled) return
        if (!invite) {
          localStorage.removeItem(PENDING_INVITE_KEY)
          setState({ kind: 'problem', message: 'This invite link was cancelled or does not exist. Ask for a new one.' })
        } else if (invite.status !== 'open') {
          localStorage.removeItem(PENDING_INVITE_KEY)
          setState({
            kind: 'problem',
            message: invite.status === 'used'
              ? 'This invite link has already been used. Ask for a new one.'
              : 'This invite link has expired. Ask for a new one.',
          })
        } else {
          setState({ kind: 'ready', invite })
        }
      })
      .catch((e) => !cancelled && setState({ kind: 'problem', message: e instanceof Error ? e.message : String(e) }))
    return () => { cancelled = true }
  }, [token, isLoading, isAuthenticated, user])

  async function handleJoin(invite: InvitePreview) {
    setState({ kind: 'joining', invite })
    try {
      const result = await acceptInvite(token)
      if (result.status === 'joined' || result.status === 'alreadyMember') {
        localStorage.removeItem(PENDING_INVITE_KEY)
        // Open the household they just joined; a full load refreshes households and libraries.
        localStorage.setItem('selectedHouseholdId', result.householdId)
        window.location.assign('/')
        return
      }
      localStorage.removeItem(PENDING_INVITE_KEY)
      setState({
        kind: 'problem',
        message: result.status === 'used'
          ? 'This invite link has already been used. Ask for a new one.'
          : result.status === 'expired'
            ? 'This invite link has expired. Ask for a new one.'
            : 'This invite link was cancelled or does not exist. Ask for a new one.',
      })
    } catch (e) {
      // Keep the link so they can open it again and retry.
      setState({ kind: 'problem', message: e instanceof Error ? e.message : String(e) })
    }
  }

  function handleNotNow() {
    localStorage.removeItem(PENDING_INVITE_KEY)
  }

  return (
    <div style={{ minHeight: '100vh', background: '#f8fafc', color: '#1e293b', display: 'flex', flexDirection: 'column' }}>
      <header style={{ background: 'white', borderBottom: '1px solid #e2e8f0', padding: '14px 20px' }}>
        <span style={{ fontWeight: 700 }}>📚 {APP_NAME}</span>
      </header>
      <main style={{ flex: 1, display: 'flex', alignItems: 'center', justifyContent: 'center', padding: 20 }}>
        <div style={{
          background: 'white',
          border: '1px solid #e2e8f0',
          borderRadius: 12,
          padding: '28px 24px',
          maxWidth: 420,
          width: '100%',
          textAlign: 'center',
          lineHeight: 1.5,
        }}>
          {state.kind === 'loading' && <p style={{ color: '#64748b' }}>Loading your invite...</p>}

          {state.kind === 'signedOut' && (
            <>
              <h1 style={{ fontSize: '1.4rem', marginTop: 0 }}>You're invited to a family library</h1>
              <p style={{ color: '#475569' }}>
                Sign in to {APP_NAME}, or make a free account, to see the invite and join.
              </p>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 10, marginTop: 18 }}>
                <button className="btn btn-primary" onClick={signup}>Create an account</button>
                <button className="btn btn-secondary" onClick={login}>I already have an account</button>
              </div>
            </>
          )}

          {(state.kind === 'ready' || state.kind === 'joining') && (
            <>
              <h1 style={{ fontSize: '1.4rem', marginTop: 0 }}>Join {state.invite.householdName}?</h1>
              <p style={{ color: '#475569' }}>
                {state.invite.invitedBy ? `${state.invite.invitedBy} invited you` : "You've been invited"} to
                this library. You'll be able to {roleText(state.invite.role)}.
              </p>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 10, marginTop: 18 }}>
                <button
                  className="btn btn-primary"
                  disabled={state.kind === 'joining'}
                  onClick={() => handleJoin(state.invite)}
                >
                  {state.kind === 'joining' ? 'Joining...' : `Join ${state.invite.householdName}`}
                </button>
                <Link to="/" onClick={handleNotNow} className="btn btn-secondary">Not now</Link>
              </div>
            </>
          )}

          {state.kind === 'problem' && (
            <>
              <h1 style={{ fontSize: '1.3rem', marginTop: 0 }}>This invite can't be used</h1>
              <p style={{ color: '#475569' }}>{state.message}</p>
              <Link to="/" className="btn btn-secondary" style={{ marginTop: 12, display: 'inline-block' }}>
                Go to my library
              </Link>
            </>
          )}
        </div>
      </main>
      <LegalLinks />
    </div>
  )
}
