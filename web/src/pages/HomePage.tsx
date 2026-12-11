import { Link } from 'react-router-dom'
import { useHousehold } from '../context/HouseholdContext'

function HomePage() {
  const { canEdit } = useHousehold()
  return (
    <div>
      <div className="page-header">
        <h1 className="page-title">Welcome to Collections Ultimate</h1>
        <p className="page-subtitle">
          Catalog your books, see where each one is, and share your library with family
        </p>
      </div>



      <div className="book-grid">

        <Link to="/library" className="card" style={{ textDecoration: 'none' }}>
          <div style={{ fontSize: '2.5rem', marginBottom: '1rem' }}>📖</div>
          <h2 style={{ marginBottom: '0.5rem', color: '#1e293b' }}>Browse Library</h2>
          <p style={{ color: '#64748b' }}>
            View and search all books in your collection
          </p>
        </Link>
        
        {canEdit && (
        <Link to="/add-book" className="card" style={{ textDecoration: 'none' }}>
          <div style={{ fontSize: '2.5rem', marginBottom: '1rem' }}>➕</div>
          <h2 style={{ marginBottom: '0.5rem', color: '#1e293b' }}>Add New Book</h2>
          <p style={{ color: '#64748b' }}>
            Scan a barcode, search by title, or type the details in
          </p>
        </Link>
        )}

        <Link to="/households" className="card" style={{ textDecoration: 'none' }}>
          <div style={{ fontSize: '2.5rem', marginBottom: '1rem' }}>🏠</div>
          <h2 style={{ marginBottom: '0.5rem', color: '#1e293b' }}>Households</h2>
          <p style={{ color: '#64748b' }}>
            Manage household members and locations
          </p>
        </Link>

        <Link to="/libraries" className="card" style={{ textDecoration: 'none' }}>
          <div style={{ fontSize: '2.5rem', marginBottom: '1rem' }}>📚</div>
          <h2 style={{ marginBottom: '0.5rem', color: '#1e293b' }}>Libraries</h2>
          <p style={{ color: '#64748b' }}>
            Create multiple libraries and manage per-library members
          </p>
        </Link>

      </div>

    </div>
  )
}

export default HomePage
