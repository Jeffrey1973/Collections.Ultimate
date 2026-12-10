import { useCallback, useEffect, useState } from 'react'
import {
  cancelInvite,
  createInvite,
  inviteLinkUrl,
  listInvites,
  type InviteRole,
  type PendingInvite,
} from '../api/backend'

const ROLE_LABEL: Record<InviteRole, string> = {
  Member: 'Member (add and edit books)',
  ReadOnly: 'ReadOnly (browse only)',
}

/**
 * Owners make a one-time link to send to family. Whoever opens it signs in (or signs up)
 * and joins this household with the role picked here. The link itself is shown only once,
 * right after it's made, because the server keeps only a fingerprint of it.
 */
export default function InviteLinkPanel({ householdId, onChanged }: {
  householdId: string
  onChanged?: () => void
}) {
  const [role, setRole] = useState<InviteRole>('Member')
  const [link, setLink] = useState<string | null>(null)
  const [copied, setCopied] = useState(false)
  const [pending, setPending] = useState<PendingInvite[]>([])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const load = useCallback(async () => {
    try {
      setPending(await listInvites(householdId))
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
    }
  }, [householdId])

  useEffect(() => {
    setLink(null)
    setError(null)
    load()
  }, [load])

  async function handleCreate() {
    setBusy(true)
    setError(null)
    setCopied(false)
    try {
      const invite = await createInvite(householdId, role)
      setLink(inviteLinkUrl(invite.token))
      await load()
      onChanged?.()
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
    } finally {
      setBusy(false)
    }
  }

  async function handleCopy() {
    if (!link) return
    try {
      await navigator.clipboard.writeText(link)
      setCopied(true)
    } catch {
      setError('Copying did not work here. Select the link and copy it yourself.')
    }
  }

  async function handleCancel(id: string) {
    setError(null)
    try {
      await cancelInvite(householdId, id)
      setPending((prev) => prev.filter((p) => p.id !== id))
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
    }
  }

  return (
    <div style={{
      background: '#f8fafc',
      border: '1px solid #e2e8f0',
      borderRadius: 10,
      padding: '1rem',
      marginBottom: '1.25rem',
    }}>
      <div style={{ fontWeight: 600, marginBottom: 4 }}>🔗 Invite with a link</div>
      <p style={{ color: '#64748b', fontSize: '0.875rem', margin: '0 0 0.75rem' }}>
        Send the link to one person by text or email. They sign in, or make an account, and join
        this household. Each link works once and stops working after 7 days.
      </p>

      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
        <label htmlFor="invite-role" style={{ fontSize: '0.875rem', color: '#475569' }}>They join as</label>
        <select
          id="invite-role"
          value={role}
          onChange={(e) => setRole(e.target.value as InviteRole)}
          style={{ padding: '0.4rem 0.5rem', borderRadius: 6, border: '1px solid #cbd5e1' }}
        >
          <option value="Member">{ROLE_LABEL.Member}</option>
          <option value="ReadOnly">{ROLE_LABEL.ReadOnly}</option>
        </select>
        <button className="btn btn-primary" onClick={handleCreate} disabled={busy}>
          {busy ? 'Making link...' : 'Make invite link'}
        </button>
      </div>

      {link && (
        <div style={{ marginTop: '0.75rem' }}>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <input
              readOnly
              value={link}
              onFocus={(e) => e.currentTarget.select()}
              aria-label="Invite link"
              style={{
                flex: '1 1 260px',
                padding: '0.45rem 0.6rem',
                borderRadius: 6,
                border: '1px solid #cbd5e1',
                fontFamily: 'monospace',
                fontSize: '0.8rem',
              }}
            />
            <button className="btn btn-secondary" onClick={handleCopy}>
              {copied ? 'Copied' : 'Copy link'}
            </button>
          </div>
          <p style={{ color: '#64748b', fontSize: '0.8rem', margin: '0.4rem 0 0' }}>
            Copy it now. For safety it won't be shown again, but you can cancel it below.
          </p>
        </div>
      )}

      {error && (
        <div style={{ color: '#dc2626', fontSize: '0.85rem', marginTop: '0.75rem' }}>{error}</div>
      )}

      {pending.length > 0 && (
        <div style={{ marginTop: '0.9rem' }}>
          <div style={{ fontSize: '0.85rem', fontWeight: 600, color: '#475569', marginBottom: 4 }}>
            Links not used yet
          </div>
          {pending.map((p) => (
            <div key={p.id} style={{
              display: 'flex',
              justifyContent: 'space-between',
              alignItems: 'center',
              gap: 8,
              padding: '0.4rem 0',
              borderTop: '1px solid #e2e8f0',
              fontSize: '0.85rem',
            }}>
              <span>
                {p.role === 'ReadOnly' ? 'ReadOnly' : 'Member'} link
                {p.invitedBy ? ` from ${p.invitedBy}` : ''}
                {' · works until '}{new Date(p.expiresUtc).toLocaleDateString()}
              </span>
              <button
                className="btn btn-secondary"
                style={{ padding: '0.2rem 0.6rem', fontSize: '0.8rem' }}
                onClick={() => handleCancel(p.id)}
              >
                Cancel link
              </button>
            </div>
          ))}
        </div>
      )}
    </div>
  )
}
