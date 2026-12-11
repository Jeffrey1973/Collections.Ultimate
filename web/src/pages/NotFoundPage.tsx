import { Link } from 'react-router-dom'

/** Shown for an address the app doesn't have, instead of an empty page. */
function NotFoundPage() {
  return (
    <div style={{ maxWidth: '32rem', margin: '3rem auto', padding: '1.5rem', textAlign: 'center' }}>
      <h2 style={{ marginTop: 0 }}>We couldn't find that page</h2>
      <p style={{ color: '#64748b' }}>The link may be old, or the page may have moved.</p>
      <div style={{ display: 'flex', gap: '0.75rem', justifyContent: 'center', flexWrap: 'wrap' }}>
        <Link className="btn btn-primary" to="/library">Go to my library</Link>
        <Link className="btn btn-secondary" to="/">Home</Link>
      </div>
    </div>
  )
}

export default NotFoundPage
