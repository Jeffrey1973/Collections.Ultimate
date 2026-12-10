import { useState } from 'react'
import { useAuth } from '../context/AuthContext'
import { deleteMyAccount, downloadLibraryCsv } from '../api/backend'
import { useHousehold } from '../context/HouseholdContext'

/** Account details and the permanent "Delete my account" action. */
export default function AccountPage() {
  const { user, logout } = useAuth()
  const [confirmText, setConfirmText] = useState('')
  const [deleting, setDeleting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [signInLeft, setSignInLeft] = useState(false)
  const { selectedHousehold } = useHousehold()
  const [downloading, setDownloading] = useState(false)
  const [downloadError, setDownloadError] = useState<string | null>(null)

  async function handleDownload() {
    if (!selectedHousehold || downloading) return
    setDownloading(true)
    setDownloadError(null)
    try {
      await downloadLibraryCsv(selectedHousehold.id)
    } catch (err) {
      setDownloadError(err instanceof Error ? err.message : 'Your library could not be downloaded. Please try again.')
    } finally {
      setDownloading(false)
    }
  }

  const canDelete = confirmText.trim() === 'DELETE' && !deleting

  async function handleDelete() {
    if (!canDelete) return
    setDeleting(true)
    setError(null)
    try {
      const result = await deleteMyAccount()
      if (result.signInRemoved) {
        logout()
      } else {
        // Data is gone but the sign-in could not be removed: say so before signing out.
        setSignInLeft(true)
        setDeleting(false)
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Your account could not be deleted. Please try again.')
      setDeleting(false)
    }
  }

  if (signInLeft) {
    return (
      <div style={{ maxWidth: 640, margin: '0 auto', padding: '24px 16px' }}>
        <h1 style={{ fontSize: '1.5rem', marginBottom: 16 }}>Your library data is deleted</h1>
        <p style={{ color: '#374151', lineHeight: 1.5 }}>
          Your account, books and cover photos have been deleted, but your sign-in could not be removed
          right now. If you sign in again you will start with a new, empty account.
        </p>
        <p style={{ color: '#374151', lineHeight: 1.5 }}>
          To have your sign-in removed too, contact the Collections Ultimate team and we will finish it for you.
        </p>
        <button
          onClick={() => logout()}
          style={{
            background: '#1e293b',
            color: 'white',
            border: 'none',
            borderRadius: 6,
            padding: '10px 18px',
            fontSize: '0.95rem',
            cursor: 'pointer',
          }}
        >
          Sign out
        </button>
      </div>
    )
  }

  return (
    <div style={{ maxWidth: 640, margin: '0 auto', padding: '24px 16px' }}>
      <h1 style={{ fontSize: '1.5rem', marginBottom: 16 }}>Account</h1>

      {user && (
        <section style={{ marginBottom: 32, color: '#374151' }}>
          <div style={{ fontWeight: 600 }}>
            {user.firstName && user.lastName ? `${user.firstName} ${user.lastName}` : user.displayName}
          </div>
          {user.email && <div style={{ color: '#64748b', marginTop: 4 }}>{user.email}</div>}
        </section>
      )}

      <section style={{
        border: '1px solid #e2e8f0',
        borderRadius: 10,
        padding: 20,
        marginBottom: 24,
      }}>
        <h2 style={{ fontSize: '1.1rem', marginTop: 0 }}>Download my library</h2>
        <p style={{ color: '#374151', lineHeight: 1.5 }}>
          Get every book in {selectedHousehold ? <strong>{selectedHousehold.name}</strong> : 'your household'} as
          a spreadsheet file (CSV), with authors, ISBNs, tags, locations, reading status and notes. It opens in
          Excel, Numbers or Google Sheets.
        </p>
        {downloadError && <div role="alert" style={{ color: '#b91c1c', marginBottom: 12 }}>{downloadError}</div>}
        <button
          onClick={handleDownload}
          disabled={!selectedHousehold || downloading}
          style={{
            background: !selectedHousehold || downloading ? '#94a3b8' : '#1e293b',
            color: 'white',
            border: 'none',
            borderRadius: 6,
            padding: '10px 18px',
            fontSize: '0.95rem',
            cursor: !selectedHousehold || downloading ? 'not-allowed' : 'pointer',
          }}
        >
          {downloading ? 'Preparing…' : 'Download CSV'}
        </button>
      </section>

      <section style={{
        border: '1px solid #fecaca',
        background: '#fef2f2',
        borderRadius: 10,
        padding: 20,
      }}>
        <h2 style={{ fontSize: '1.1rem', color: '#b91c1c', marginTop: 0 }}>Delete my account</h2>
        <p style={{ color: '#374151', lineHeight: 1.5 }}>
          This permanently deletes your account and your sign-in. Households where you are the only
          member are deleted too, with every book, cover photo, library, location and tag in them.
        </p>
        <p style={{ color: '#374151', lineHeight: 1.5 }}>
          In a household you share with someone else, the books stay with that household and you are
          removed from it. If you were its only owner, the longest-standing member becomes the owner.
        </p>
        <p style={{ color: '#374151', lineHeight: 1.5 }}>This can't be undone.</p>

        <label htmlFor="confirm-delete" style={{ display: 'block', fontWeight: 600, marginBottom: 6 }}>
          Type DELETE to confirm
        </label>
        <input
          id="confirm-delete"
          value={confirmText}
          onChange={e => setConfirmText(e.target.value)}
          autoComplete="off"
          autoCapitalize="characters"
          disabled={deleting}
          style={{
            width: '100%',
            maxWidth: 240,
            padding: '8px 10px',
            border: '1px solid #d1d5db',
            borderRadius: 6,
            fontSize: '1rem',
            marginBottom: 12,
          }}
        />

        {error && <div role="alert" style={{ color: '#b91c1c', marginBottom: 12 }}>{error}</div>}

        <div>
          <button
            onClick={handleDelete}
            disabled={!canDelete}
            style={{
              background: canDelete ? '#dc2626' : '#fca5a5',
              color: 'white',
              border: 'none',
              borderRadius: 6,
              padding: '10px 18px',
              fontSize: '0.95rem',
              cursor: canDelete ? 'pointer' : 'not-allowed',
            }}
          >
            {deleting ? 'Deleting…' : 'Delete my account'}
          </button>
        </div>
      </section>
    </div>
  )
}
