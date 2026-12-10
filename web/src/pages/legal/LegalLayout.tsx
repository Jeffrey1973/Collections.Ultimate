import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { APP_NAME, LAST_UPDATED } from './site'

/** Plain, readable page used for the public privacy, terms and support pages (no sign-in needed). */
export default function LegalLayout({ title, showUpdated = true, children }: {
  title: string
  showUpdated?: boolean
  children: ReactNode
}) {
  return (
    <div style={{ minHeight: '100vh', background: '#f8fafc', color: '#1e293b' }}>
      <header style={{ background: 'white', borderBottom: '1px solid #e2e8f0', padding: '14px 20px' }}>
        <Link to="/" style={{ fontWeight: 700, color: '#1e293b', textDecoration: 'none' }}>📚 {APP_NAME}</Link>
      </header>
      <main style={{ maxWidth: 760, margin: '0 auto', padding: '28px 20px 48px', lineHeight: 1.6 }}>
        <h1 style={{ fontSize: '1.7rem', marginBottom: 4 }}>{title}</h1>
        {showUpdated && <p style={{ color: '#64748b', marginTop: 0 }}>Last updated {LAST_UPDATED}</p>}
        {children}
      </main>
      <LegalLinks />
    </div>
  )
}

/** Footer links to the three public pages. */
export function LegalLinks({ color = '#64748b' }: { color?: string }) {
  const style = { color, textDecoration: 'none', margin: '0 10px', fontSize: '0.85rem' }
  return (
    <nav aria-label="Legal" style={{ textAlign: 'center', padding: '16px 0' }}>
      <Link to="/privacy" style={style}>Privacy</Link>
      <Link to="/terms" style={style}>Terms</Link>
      <Link to="/support" style={style}>Support</Link>
    </nav>
  )
}
