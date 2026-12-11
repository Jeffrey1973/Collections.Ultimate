import { useState, useEffect, useRef } from 'react'
import { useNavigate, useLocation } from 'react-router-dom'
import BarcodeScanner from '../components/BarcodeScanner'
import BookSelectionModal from '../components/BookSelectionModal'
import { searchBookMultiple, Book, type SearchHints } from '../api/books'
import { createBook, friendlyErrorMessage, mapBookToIngestRequest, getDedupIndex, normalizeTitle, getAllHouseholdLocations, getItems, mapSearchResultToBook, getHouseholdPlan, isBookLimitError, IdentifierType, ContributorRole, SubjectScheme, type CreateBookIngestRequest, type DedupIndex, type HouseholdPlan } from '../api/backend'
import { addBookLimitLine } from '../api/planRoom'
import { asIsbn, duplicateReasons } from './addBookHelpers'
import { useHousehold } from '../context/HouseholdContext'
import { useLibrary } from '../context/LibraryContext'
import DuplicateComparison from '../components/DuplicateComparison'
import { 
  FIELD_CATEGORIES, 
  FIELD_DEFINITIONS, 
  DEFAULT_MAIN_FIELDS,
  getFieldsByCategory,
  type FieldConfig,
  type CategoryKey 
} from '../config/field-config'

// Fields that contribute to search refinement — shown in hints panel before a book is populated
const SEARCH_HINT_FIELD_KEYS: string[] = [
  'publisher', 'placeOfPublication', 'publishedDate', 'language', 'categories',
]

/** A blank add-book form. */
function emptyForm(): Partial<Book> {
  return {
    title: '',
    author: '',
    isbn: '',
    description: '',
    publisher: '',
    publishedDate: '',
    pageCount: undefined,
    coverImageUrl: '',
    language: 'en',
    subtitle: '',
    customFields: {},
  }
}

function AddBookPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const { selectedHousehold, isLoading: isLoadingHousehold } = useHousehold()
  const { selectedLibrary } = useLibrary()
  const [showScanner, setShowScanner] = useState(false)
  const [showBookSelection, setShowBookSelection] = useState(false)
  const [searchResults, setSearchResults] = useState<Array<Partial<Book> & { isbn?: string }>>([])
  const [isLoading, setIsLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  // "Save and scan next": stay on this page after saving and open the camera again
  const scanNextRef = useRef(false)
  const [addedNotice, setAddedNotice] = useState<string | null>(null)
  const [addedCount, setAddedCount] = useState(0)
  const [searchInput, setSearchInput] = useState('')
  const [searchProgress, setSearchProgress] = useState<{ current: number; total: number; apiName: string } | null>(null)
  const [showRefinements, setShowRefinements] = useState(false)
  const [knownLocations, setKnownLocations] = useState<{id: string, name: string}[]>([])
  // The household's plan, so the free limit shows before it stops a save (null = unknown or no limit)
  const [plan, setPlan] = useState<HouseholdPlan | null>(null)
  // What was last searched or scanned, for "None of these" and an ISBN with no match
  const lastQueryRef = useRef('')
  // The library's ISBNs and titles, fetched once and kept up to date as books are added
  const dedupIndexRef = useRef<DedupIndex | null>(null)
  const errorRef = useRef<HTMLDivElement | null>(null)
  // Shown as soon as a lookup finds a book that may already be in the library
  const [earlyDuplicate, setEarlyDuplicate] = useState<string[] | null>(null)
  // Set when the person chose to add another copy, so Save doesn't ask again
  const duplicateAcceptedRef = useRef(false)
  // The comparison was opened from the early warning: closing it goes back to the form
  const comparingFromBannerRef = useRef(false)
  
  // Expanded categories state
  const [expandedCategories, setExpandedCategories] = useState<Set<CategoryKey>>(
    new Set(['basic']) // Basic category expanded by default
  )
  
  // Duplicate warning
  const [showDuplicateWarning, setShowDuplicateWarning] = useState(false)
  const [duplicateMatches, setDuplicateMatches] = useState<string[]>([])
  const [existingDuplicates, setExistingDuplicates] = useState<any[]>([])
  
  // Custom fields
  const [customFields, setCustomFields] = useState<Record<string, any>>({})
  const [newCustomFieldName, setNewCustomFieldName] = useState('')
  const [newCustomFieldValue, setNewCustomFieldValue] = useState('')
  
  // Form state - initialize with all possible fields
  const [formData, setFormData] = useState<Partial<Book>>(() => emptyForm())

  const limitLine = addBookLimitLine(plan)

  // Derived: whether a book has been populated from search results
  const isBookPopulated = !!(formData.title && (formData.title as string).trim())

  // Open the camera straight away when the library's "Scan a barcode" button sent us here
  useEffect(() => {
    if ((location.state as { openScanner?: boolean } | null)?.openScanner) {
      setShowScanner(true)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // Pre-populate form when duplicating from an existing book
  useEffect(() => {
    const state = location.state as { duplicateFrom?: Partial<Book> } | null
    if (state?.duplicateFrom) {
      const src = state.duplicateFrom
      setFormData(prev => ({
        ...prev,
        ...src,
        // Keep the original title as-is (no suffix)
        title: src.title || prev.title,
      }))
      // Also populate custom fields if present
      if (src.customFields && typeof src.customFields === 'object') {
        setCustomFields(src.customFields as Record<string, any>)
      }
      // Clear the state so refreshing doesn't re-duplicate
      window.history.replaceState({}, '')
    }
  }, []) // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (selectedHousehold) {
      getAllHouseholdLocations(selectedHousehold.id)
        .then(setKnownLocations)
        .catch(() => {})
      dedupIndexRef.current = null
      refreshPlan()
    }
  }, [selectedHousehold])

  // A save error appears at the top of the form, away from the buttons, so bring it into view.
  useEffect(() => {
    if (error) errorRef.current?.scrollIntoView({ behavior: 'smooth', block: 'center' })
  }, [error])

  function refreshPlan() {
    if (!selectedHousehold) return
    getHouseholdPlan(selectedHousehold.id).then(setPlan).catch(() => setPlan(null))
  }

  async function loadDedupIndex(): Promise<DedupIndex> {
    if (!selectedHousehold) return { barcodes: [], normalizedTitles: [], identifiers: [] }
    if (!dedupIndexRef.current) dedupIndexRef.current = await getDedupIndex(selectedHousehold.id)
    return dedupIndexRef.current
  }

  /**
   * Fills the form from a lookup. The shelf already chosen stays (lookups don't know it), and so
   * does the ISBN that was scanned when the book site didn't return one. Then checks right away
   * whether the book is already in the library, rather than waiting for Save.
   */
  function applyLookup(book: Partial<Book> & { isbn?: string }) {
    const scanned = asIsbn(lastQueryRef.current)
    let filled: Partial<Book> = book
    setFormData(prev => {
      filled = {
        ...book,
        location: book.location || prev.location,
        locationId: book.locationId || prev.locationId,
        isbn: book.isbn || book.isbn13 || book.isbn10 ? book.isbn : (scanned ?? book.isbn),
      }
      return filled
    })
    if (book.customFields) setCustomFields(book.customFields)
    setSearchInput('')
    duplicateAcceptedRef.current = false
    setEarlyDuplicate(null)
    // Best effort: if it fails, Save still checks.
    loadDedupIndex()
      .then(index => {
        const reasons = duplicateReasons({ ...book, isbn: filled.isbn }, index)
        setEarlyDuplicate(reasons.length > 0 ? reasons : null)
      })
      .catch(() => {})
  }

  /** Finds books in the library like this one, for the side-by-side comparison. */
  async function loadExistingMatches(book: Partial<Book>) {
    if (!selectedHousehold) return []
    const isbn = (book.isbn13 || book.isbn || book.isbn10 || '') as string
    try {
      // The ISBN finds the exact edition; the title finds other editions of the same book.
      const byIsbn = isbn ? await getItems(selectedHousehold.id, { q: isbn, take: 5 }) : { items: [] }
      const byTitle = await getItems(selectedHousehold.id, { q: book.title as string, take: 5 })
      const seen = new Set<string>()
      return [...byIsbn.items, ...byTitle.items]
        .map(item => mapSearchResultToBook(item))
        .filter(b => (seen.has(b.id) ? false : (seen.add(b.id), true)))
        .slice(0, 5)
        .map(b => ({
          id: b.id,
          title: b.title,
          subtitle: b.subtitle,
          author: b.author,
          isbn13: b.isbn13 || b.isbn,
          isbn10: b.isbn10,
          publisher: b.publisher,
          publishedDate: b.publishedDate,
          pageCount: b.pageCount,
          format: b.format,
          binding: b.binding,
          language: b.language,
          location: b.location,
          coverImageUrl: b.coverImageUrl,
          coverImageFallbacks: b.coverImageFallbacks,
          editionStatement: b.editionStatement,
        }))
    } catch {
      return []
    }
  }

  async function compareWithExisting() {
    if (!earlyDuplicate) return
    setExistingDuplicates(await loadExistingMatches(formData))
    setDuplicateMatches(earlyDuplicate)
    comparingFromBannerRef.current = true
    setShowDuplicateWarning(true)
  }

  function addAnotherCopy() {
    duplicateAcceptedRef.current = true
    setEarlyDuplicate(null)
  }

  function handleBarcodeScanned(isbn: string) {
    setShowScanner(false)
    setSearchInput(isbn)
    handleSearch(isbn)
  }

  async function handleSearch(query: string) {
    lastQueryRef.current = query
    setIsLoading(true)
    setError(null)
    setSearchProgress({ current: 0, total: 3, apiName: 'Starting search...' })
    
    try {
      // Auto-gather filled form fields as search hints
      const hints: SearchHints = {}
      if (formData.publisher) hints.publisher = formData.publisher as string
      if ((formData as any).placeOfPublication) hints.place = (formData as any).placeOfPublication
      if (formData.publishedDate) hints.year = String(formData.publishedDate).slice(0, 4)
      if (formData.language && formData.language !== 'en') hints.language = formData.language as string
      if (formData.categories && formData.categories.length > 0) hints.subject = (formData.categories as string[])[0]

      const hasHints = Object.keys(hints).length > 0
      if (hasHints) console.log('🔎 Auto-detected form hints:', hints)

      // Use multiple results search with form hints
      const results = await searchBookMultiple(query, (current, total, status) => {
        setSearchProgress({ current, total, apiName: status })
      }, hasHints ? hints : undefined)

      if (results && results.length > 0) {
        if (results.length === 1) {
          // Only one result, use it directly
          applyLookup(results[0])
        } else {
          // Multiple results, show selection modal
          setSearchResults(results)
          setShowBookSelection(true)
        }
      } else {
        // Keep what was typed or scanned, so it isn't lost
        const isbn = asIsbn(query)
        if (isbn) {
          setFormData(prev => ({ ...prev, isbn }))
          setSearchInput('')
          setError(`We couldn't find a book with ISBN ${isbn}. The ISBN is filled in below, so you can type the title and author yourself.`)
        } else {
          setError(`We couldn't find "${query}". Try other words, or fill in the details below.`)
        }
      }
    } catch (err: any) {
      const errorMsg = err?.message || 'Failed to search. Please try again.'
      setError(errorMsg)
      console.error('Search error:', err)
      console.error('Error details:', err?.stack)
    } finally {
      setIsLoading(false)
      setSearchProgress(null)
    }
  }

  function handleBookSelected(book: Partial<Book> & { isbn?: string }) {
    setShowBookSelection(false)
    setSearchResults([])
    applyLookup(book)
  }

  /** None of the matches is right: close the list and keep the scanned ISBN for typing it in. */
  function handleEnterManually() {
    setShowBookSelection(false)
    setSearchResults([])
    const isbn = asIsbn(lastQueryRef.current)
    if (isbn) setFormData(prev => ({ ...prev, isbn }))
    setSearchInput('')
  }

  function handleSearchSubmit(e: React.FormEvent) {
    e.preventDefault()
    if (searchInput.trim()) {
      handleSearch(searchInput.trim())
    }
  }

  function handleInputChange(field: keyof Book, value: any) {
    setFormData({
      ...formData,
      [field]: value,
    })
  }

  function handleArrayFieldChange(field: keyof Book, value: string) {
    const items = value.split(',').map(s => s.trim()).filter(s => s.length > 0)
    setFormData({
      ...formData,
      [field]: items,
    })
  }

  function toggleCategory(category: CategoryKey) {
    setExpandedCategories(prev => {
      const next = new Set(prev)
      if (next.has(category)) {
        next.delete(category)
      } else {
        next.add(category)
      }
      return next
    })
  }

  function expandAll() {
    setExpandedCategories(new Set(FIELD_CATEGORIES.map(c => c.key)))
  }

  function collapseAll() {
    setExpandedCategories(new Set(['basic']))
  }

  function addCustomField() {
    if (newCustomFieldName.trim()) {
      setCustomFields({
        ...customFields,
        [newCustomFieldName.trim()]: newCustomFieldValue,
      })
      setNewCustomFieldName('')
      setNewCustomFieldValue('')
    }
  }

  function removeCustomField(fieldName: string) {
    const updated = { ...customFields }
    delete updated[fieldName]
    setCustomFields(updated)
  }

  async function saveBook() {
    if (!selectedHousehold) return
    setIsLoading(true)
    setError(null)
    try {
      const finalData = {
        ...formData,
        customFields: Object.keys(customFields).length > 0 ? customFields : undefined,
      }
      const bookRequest = mapBookToIngestRequest(finalData)
      // Put the book in the library the person is looking at
      if (selectedLibrary) bookRequest.item.libraryId = selectedLibrary.id
      await createBook(bookRequest, selectedHousehold.id)
      // The new book counts from now on: for duplicates and toward the free limit.
      const index = dedupIndexRef.current
      if (index) {
        for (const id of [finalData.isbn13, finalData.isbn10, finalData.isbn]) {
          if (typeof id === 'string' && id.trim()) index.identifiers.push(id.trim())
        }
        if (finalData.title) index.normalizedTitles.push(normalizeTitle(finalData.title as string))
      }
      setPlan(p => (p ? { ...p, books: p.books + 1 } : p))
      duplicateAcceptedRef.current = false
      setEarlyDuplicate(null)
      if (scanNextRef.current) {
        // Stay here, clear the form and open the camera for the next book. The shelf stays,
        // since a run of scans is usually one shelf.
        const count = addedCount + 1
        const shelf = finalData.location ? ` It's on ${finalData.location}, and the next one will be too.` : ''
        setAddedCount(count)
        setAddedNotice(`Added "${finalData.title}".${shelf} ${count === 1 ? '1 book' : `${count} books`} added so far. Scan the next one.`)
        setFormData({ ...emptyForm(), location: finalData.location, locationId: finalData.locationId })
        setCustomFields({})
        setSearchInput('')
        window.scrollTo({ top: 0 })
        setShowScanner(true)
      } else {
        navigate('/library', { state: { refreshTs: Date.now() } })
      }
    } catch (err) {
      setError(friendlyErrorMessage(err, "We couldn't add this book. Please try again."))
      if (isBookLimitError(err)) refreshPlan()
      console.error('Failed to add book:', err)
    } finally {
      setIsLoading(false)
      // Pressing Enter later should be a plain save unless the button is chosen again
      scanNextRef.current = false
    }
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    
    if (!selectedHousehold) {
      setError('No household selected. Please select a library from the dropdown.')
      return
    }

    if (!formData.title || !formData.author) {
      setError('Title and Author are required')
      return
    }

    // Check for duplicates before saving, unless the person already chose to add another copy
    if (!duplicateAcceptedRef.current) {
      try {
        const reasons = duplicateReasons(formData, await loadDedupIndex())
        if (reasons.length > 0) {
          setExistingDuplicates(await loadExistingMatches(formData))
          setDuplicateMatches(reasons)
          comparingFromBannerRef.current = false
          setShowDuplicateWarning(true)
          return
        }
      } catch (err) {
        // If the duplicate check fails, save anyway
        console.warn('Duplicate check failed, proceeding with save:', err)
      }
    }

    await saveBook()
  }

  function handleCancel() {
    navigate(-1)
  }

  // Render a single field based on its configuration
  function renderField(fieldConfig: FieldConfig) {
    const value = formData[fieldConfig.key]
    const isRequired = fieldConfig.required
    
    return (
      <div key={fieldConfig.key} style={{ marginBottom: '1rem' }}>
        <label style={{ display: 'block', marginBottom: '0.5rem', fontWeight: 500, fontSize: '0.9rem' }}>
          {fieldConfig.label} 
          {isRequired && <span style={{ color: '#dc2626' }}> *</span>}
          {fieldConfig.source && (
            <span style={{ 
              marginLeft: '0.5rem', 
              fontSize: '0.75rem', 
              color: '#64748b',
              fontWeight: 'normal'
            }}>
              ({fieldConfig.source})
            </span>
          )}
        </label>
        {fieldConfig.description && (
          <p style={{ fontSize: '0.75rem', color: '#64748b', marginBottom: '0.5rem' }}>
            {fieldConfig.description}
          </p>
        )}
        
        {fieldConfig.type === 'textarea' ? (
          <textarea
            className="search-input"
            value={value as string || ''}
            onChange={(e) => handleInputChange(fieldConfig.key, e.target.value)}
            rows={3}
            placeholder={fieldConfig.placeholder}
            style={{ resize: 'vertical', fontSize: '0.9rem' }}
            required={isRequired}
          />
        ) : fieldConfig.type === 'number' ? (
          <input
            type="number"
            className="search-input"
            value={value as number || ''}
            onChange={(e) => handleInputChange(fieldConfig.key, parseFloat(e.target.value) || undefined)}
            placeholder={fieldConfig.placeholder}
            style={{ fontSize: '0.9rem' }}
            required={isRequired}
          />
        ) : fieldConfig.type === 'boolean' ? (
          <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem' }}>
            <input
              type="checkbox"
              checked={value as boolean || false}
              onChange={(e) => handleInputChange(fieldConfig.key, e.target.checked)}
              style={{ width: '20px', height: '20px' }}
            />
            <span style={{ fontSize: '0.9rem' }}>Yes</span>
          </div>
        ) : fieldConfig.type === 'array' ? (
          <div>
            <input
              type="text"
              className="search-input"
              value={Array.isArray(value) ? value.join(', ') : ''}
              onChange={(e) => handleArrayFieldChange(fieldConfig.key, e.target.value)}
              placeholder={fieldConfig.placeholder || 'Comma-separated values'}
              style={{ fontSize: '0.9rem' }}
            />
            <p style={{ fontSize: '0.7rem', color: '#64748b', marginTop: '0.25rem' }}>
              Separate multiple values with commas
            </p>
          </div>
        ) : fieldConfig.key === 'location' && knownLocations.length > 0 ? (
          <select
            className="search-input"
            value={formData.locationId as string || ''}
            onChange={(e) => {
              const locId = e.target.value
              const locName = knownLocations.find(l => l.id === locId)?.name || ''
              setFormData(prev => ({ ...prev, locationId: locId, location: locName }))
            }}
            style={{ fontSize: '0.9rem' }}
            required={isRequired}
          >
            <option value="">— Select Location —</option>
            {knownLocations.map(loc => (
              <option key={loc.id} value={loc.id}>{loc.name}</option>
            ))}
          </select>
        ) : (
          <input
            type={fieldConfig.type}
            className="search-input"
            value={value as string || ''}
            onChange={(e) => handleInputChange(fieldConfig.key, e.target.value)}
            placeholder={fieldConfig.placeholder}
            style={{ fontSize: '0.9rem' }}
            required={isRequired}
          />
        )}
      </div>
    )
  }

  // Render a category section
  function renderCategory(category: CategoryKey) {
    const categoryConfig = FIELD_CATEGORIES.find(c => c.key === category)
    if (!categoryConfig) return null
    
    let fields = getFieldsByCategory(category)

    // When search hints panel is visible, hide hint fields from their normal categories
    if (!isBookPopulated) {
      fields = fields.filter(f => !SEARCH_HINT_FIELD_KEYS.includes(f.key))
    }

    if (fields.length === 0) return null
    
    const isExpanded = expandedCategories.has(category)
    const hasData = fields.some(field => {
      const value = formData[field.key]
      return value !== undefined && value !== '' && value !== null
    })
    
    return (
      <div 
        key={category}
        style={{
          marginBottom: '1rem',
          border: '1px solid #e2e8f0',
          borderRadius: '8px',
          overflow: 'hidden',
          backgroundColor: hasData ? '#f0fdf4' : 'white',
        }}
      >
        <button
          type="button"
          onClick={() => toggleCategory(category)}
          style={{
            width: '100%',
            padding: '1rem',
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            backgroundColor: isExpanded ? '#f8fafc' : 'white',
            border: 'none',
            cursor: 'pointer',
            textAlign: 'left',
            fontSize: '1rem',
            fontWeight: 600,
          }}
        >
          <div style={{ display: 'flex', alignItems: 'center', gap: '0.75rem' }}>
            <span style={{ fontSize: '1.5rem' }}>{categoryConfig.icon}</span>
            <div>
              <div>{categoryConfig.label}</div>
              <div style={{ fontSize: '0.75rem', fontWeight: 'normal', color: '#64748b' }}>
                {categoryConfig.description}
              </div>
            </div>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem' }}>
            {hasData && (
              <span style={{ 
                fontSize: '0.75rem', 
                backgroundColor: '#10b981', 
                color: 'white', 
                padding: '0.25rem 0.5rem', 
                borderRadius: '12px' 
              }}>
                Has Data
              </span>
            )}
            <span style={{ fontSize: '1.25rem' }}>
              {isExpanded ? '▼' : '▶'}
            </span>
          </div>
        </button>
        
        {isExpanded && (
          <div style={{ padding: '1rem', borderTop: '1px solid #e2e8f0' }}>
            {fields.map(field => renderField(field))}
          </div>
        )}
      </div>
    )
  }

  // Show loading state while households are loading
  if (isLoadingHousehold) {
    return (
      <div className="page-header">
        <h1 className="page-title">Add New Book</h1>
        <div style={{ padding: '2rem', textAlign: 'center' }}>
          Loading households...
        </div>
      </div>
    )
  }

  // Show error if no household selected
  if (!selectedHousehold) {
    return (
      <div className="page-header">
        <h1 className="page-title">Add New Book</h1>
        <div style={{
          padding: '2rem',
          textAlign: 'center',
          backgroundColor: '#fff3cd',
          border: '1px solid #ffc107',
          borderRadius: '4px',
          margin: '2rem 0',
        }}>
          <p style={{ marginBottom: '1rem' }}>
            ⚠️ No household/library found. Please create one first.
          </p>
          <button 
            onClick={() => navigate('/')} 
            className="btn btn-primary"
          >
            Go to Home
          </button>
        </div>
      </div>
    )
  }

  return (
    <div>
      <div className="page-header">
        <h1 className="page-title">Add New Book</h1>
        <p className="page-subtitle">
          Scan a barcode, search by ISBN, or fill out manually
        </p>
      </div>

      {/* ===== Unified Search Section ===== */}
      <form onSubmit={handleSearchSubmit} style={{
        marginBottom: '2rem',
        border: '1px solid #e2e8f0',
        borderRadius: '12px',
        overflow: 'hidden',
        backgroundColor: 'white',
        boxShadow: '0 1px 3px rgba(0,0,0,0.08)',
      }}>
        {/* ── Search Input ── */}
        <div style={{
          padding: '1.25rem 1.25rem 1rem',
          backgroundColor: '#f8fafc',
        }}>
          <div style={{
            display: 'flex',
            alignItems: 'center',
            gap: '0.5rem',
            marginBottom: '0.75rem',
            fontSize: '0.85rem',
            fontWeight: 600,
            color: '#334155',
            textTransform: 'uppercase',
            letterSpacing: '0.05em',
          }}>
            <span>🔍</span>
            <span>Search</span>
          </div>
          <input
            type="text"
            className="search-input"
            placeholder="ISBN, title, or 'Title by Author'"
            value={searchInput}
            onChange={(e) => setSearchInput(e.target.value)}
            style={{ width: '100%' }}
          />
          <p style={{ fontSize: '0.75rem', color: '#64748b', margin: '0.5rem 0 0 0' }}>
            Examples: "9780143127741" or "Body Keeps Score" or "Sapiens by Yuval Noah Harari"
          </p>
        </div>

        {/* ── Refinements (collapsible) ── visible only before a book is populated */}
        {!isBookPopulated && (
          <div style={{ borderTop: '1px solid #e2e8f0' }}>
            <button
              type="button"
              onClick={() => setShowRefinements(prev => !prev)}
              style={{
                width: '100%',
                display: 'flex',
                alignItems: 'center',
                justifyContent: 'space-between',
                padding: '0.75rem 1.25rem',
                backgroundColor: '#fffdf5',
                border: 'none',
                cursor: 'pointer',
                borderBottom: showRefinements ? '1px solid #fde68a' : 'none',
              }}
            >
              <div style={{
                display: 'flex',
                alignItems: 'center',
                gap: '0.5rem',
                fontSize: '0.85rem',
                fontWeight: 600,
                color: '#92400e',
                textTransform: 'uppercase',
                letterSpacing: '0.05em',
              }}>
                <span>🎯</span>
                <span>Refinements</span>
                <span style={{ fontSize: '0.75rem', fontWeight: 400, fontStyle: 'italic', color: '#a16207', textTransform: 'none', letterSpacing: 'normal' }}>
                  — optional, auto-applied to search
                </span>
              </div>
              <span style={{ fontSize: '1rem', color: '#92400e', transition: 'transform 0.2s', transform: showRefinements ? 'rotate(180deg)' : 'rotate(0deg)' }}>
                ▼
              </span>
            </button>
            {showRefinements && (
              <div style={{
                padding: '1rem 1.25rem',
                backgroundColor: '#fffdf5',
              }}>
                <div className="two-col-grid">
                  <div>
                    <label style={{ display: 'block', fontSize: '0.8rem', fontWeight: 500, marginBottom: '0.25rem', color: '#78350f' }}>
                      Publisher
                    </label>
                    <input
                      type="text"
                      className="search-input"
                      value={formData.publisher as string || ''}
                      onChange={(e) => handleInputChange('publisher', e.target.value)}
                      placeholder="e.g., Oxford University Press"
                      style={{ fontSize: '0.85rem', padding: '0.5rem' }}
                    />
                  </div>
                  <div>
                    <label style={{ display: 'block', fontSize: '0.8rem', fontWeight: 500, marginBottom: '0.25rem', color: '#78350f' }}>
                      Place of Publication
                    </label>
                    <input
                      type="text"
                      className="search-input"
                      value={(formData as any).placeOfPublication || ''}
                      onChange={(e) => handleInputChange('placeOfPublication', e.target.value)}
                      placeholder="e.g., London, New York"
                      style={{ fontSize: '0.85rem', padding: '0.5rem' }}
                    />
                  </div>
                  <div>
                    <label style={{ display: 'block', fontSize: '0.8rem', fontWeight: 500, marginBottom: '0.25rem', color: '#78350f' }}>
                      Year Published
                    </label>
                    <input
                      type="text"
                      className="search-input"
                      value={formData.publishedDate as string || ''}
                      onChange={(e) => handleInputChange('publishedDate', e.target.value)}
                      placeholder="e.g., 1965"
                      style={{ fontSize: '0.85rem', padding: '0.5rem' }}
                    />
                  </div>
                  <div>
                    <label style={{ display: 'block', fontSize: '0.8rem', fontWeight: 500, marginBottom: '0.25rem', color: '#78350f' }}>
                      Language
                    </label>
                    <input
                      type="text"
                      className="search-input"
                      value={formData.language as string || ''}
                      onChange={(e) => handleInputChange('language', e.target.value)}
                      placeholder="e.g., en, es, fr"
                      style={{ fontSize: '0.85rem', padding: '0.5rem' }}
                    />
                  </div>
                  <div style={{ gridColumn: '1 / -1' }}>
                    <label style={{ display: 'block', fontSize: '0.8rem', fontWeight: 500, marginBottom: '0.25rem', color: '#78350f' }}>
                      Subject / Category
                    </label>
                    <input
                      type="text"
                      className="search-input"
                      value={Array.isArray(formData.categories) ? (formData.categories as string[]).join(', ') : ''}
                      onChange={(e) => handleArrayFieldChange('categories', e.target.value)}
                      placeholder="e.g., Church History, Theology"
                      style={{ fontSize: '0.85rem', padding: '0.5rem' }}
                    />
                  </div>
                </div>
              </div>
            )}
          </div>
        )}

        {/* ── Action Buttons ── */}
        <div className="search-action-buttons" style={{
          display: 'flex',
          gap: '0.5rem',
          alignItems: 'stretch',
          padding: '1rem 1.25rem',
          borderTop: '1px solid #e2e8f0',
          backgroundColor: '#f8fafc',
          flexWrap: 'wrap',
        }}>
          <button
            type="submit"
            className="btn btn-secondary"
            disabled={isLoading || !searchInput.trim()}
            style={{ flex: 1 }}
          >
            {isLoading ? 'Searching...' : '🔍 Search Book'}
          </button>
          <button
            type="button"
            onClick={() => {
              setFormData({
                title: '',
                author: '',
                isbn: '',
                description: '',
                publisher: '',
                publishedDate: '',
                pageCount: undefined,
                coverImageUrl: '',
                language: 'en',
                subtitle: '',
                customFields: {},
              })
              setCustomFields({})
              setSearchInput('')
              setError(null)
            }}
            className="btn"
            style={{
              backgroundColor: '#6b7280',
              color: 'white',
              padding: '0.75rem 1.25rem',
            }}
          >
            🗑️ Clear
          </button>
          <button
            type="button"
            onClick={() => setShowScanner(true)}
            className="btn btn-primary"
            style={{
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'center',
              padding: '0.75rem 1.25rem',
              gap: '0.5rem',
              whiteSpace: 'nowrap',
            }}
          >
            <span style={{ fontSize: '1.2rem' }}>📷</span>
            <span>Scan Barcode</span>
          </button>
        </div>
      </form>

      {/* Free limit, shown before it stops a save */}
      {limitLine && (
        <div role={limitLine.full ? 'alert' : 'status'} style={{
          padding: limitLine.low ? '0.75rem 1rem' : '0 0.25rem',
          marginBottom: '1rem',
          backgroundColor: limitLine.low ? '#fffbeb' : undefined,
          border: limitLine.low ? '1px solid #fcd34d' : undefined,
          borderRadius: '6px',
          color: limitLine.low ? '#92400e' : '#64748b',
          fontSize: '0.9rem',
        }}>
          {limitLine.text}
        </div>
      )}

      {/* Shown as soon as a lookup finds a book that may already be in the library */}
      {earlyDuplicate && (
        <div role="alert" style={{
          padding: '0.85rem 1rem', marginBottom: '1rem', borderRadius: '6px',
          backgroundColor: '#fffbeb', border: '1px solid #fcd34d', color: '#92400e',
        }}>
          <div style={{ fontWeight: 600, marginBottom: '0.25rem' }}>You may already have this book</div>
          <div style={{ fontSize: '0.9rem', marginBottom: '0.6rem' }}>{earlyDuplicate.join('. ')}.</div>
          <div style={{ display: 'flex', gap: '0.5rem', flexWrap: 'wrap' }}>
            <button type="button" className="btn btn-secondary" onClick={compareWithExisting}>
              Compare with yours
            </button>
            <button type="button" className="btn btn-secondary" onClick={addAnotherCopy}>
              Add another copy
            </button>
          </div>
        </div>
      )}

      {/* Error Message */}
      {addedNotice && !error && (
        <div role="status" style={{
          padding: '1rem',
          marginBottom: '1rem',
          backgroundColor: '#f0fdf4',
          border: '1px solid #bbf7d0',
          borderRadius: '4px',
          color: '#166534',
        }}>
          {addedNotice}
        </div>
      )}

      {error && (
        <div ref={errorRef} role="alert" style={{
          padding: '1rem',
          marginBottom: '1rem',
          backgroundColor: '#fee',
          border: '1px solid #fcc',
          borderRadius: '4px',
          color: '#c33',
        }}>
          {error}
        </div>
      )}

      {/* Progress Bar */}
      {searchProgress && (
        <div style={{
          padding: '1rem',
          marginBottom: '1rem',
          backgroundColor: '#e3f2fd',
          border: '1px solid #90caf9',
          borderRadius: '4px',
        }}>
          <div style={{ marginBottom: '0.5rem', fontWeight: 'bold' }}>
            Searching APIs ({searchProgress.current}/{searchProgress.total})
          </div>
          <div style={{ marginBottom: '0.5rem', fontSize: '0.9rem', color: '#666' }}>
            {searchProgress.apiName}
          </div>
          <div style={{
            width: '100%',
            height: '8px',
            backgroundColor: '#ddd',
            borderRadius: '4px',
            overflow: 'hidden',
          }}>
            <div style={{
              width: `${(searchProgress.current / searchProgress.total) * 100}%`,
              height: '100%',
              backgroundColor: '#2196f3',
              transition: 'width 0.3s ease',
            }} />
          </div>
        </div>
      )}

      {/* Data Sources Info */}
      {formData.dataSources && formData.dataSources.length > 0 && (
        <div style={{
          padding: '1rem',
          backgroundColor: '#dbeafe',
          border: '1px solid #3b82f6',
          borderRadius: '8px',
          marginBottom: '1.5rem',
          color: '#1e40af',
          fontSize: '0.875rem',
        }}>
          <strong>✓ Book data loaded from:</strong> {formData.dataSources.join(', ')}
        </div>
      )}

      {/* Cover Image Preview */}
      {formData.coverImageUrl && (
        <div style={{
          display: 'flex',
          justifyContent: 'center',
          marginBottom: '1.5rem',
        }}>
          <img
            src={formData.coverImageUrl}
            alt="Book cover"
            style={{
              maxWidth: '200px',
              borderRadius: '8px',
              boxShadow: '0 4px 6px rgba(0, 0, 0, 0.1)',
            }}
          />
        </div>
      )}

      {/* Book Form with Collapsible Categories */}
      <form id="add-book-form" onSubmit={handleSubmit} className="card" style={{ maxWidth: 'none' }}>
        <div style={{ 
          display: 'flex', 
          justifyContent: 'space-between', 
          alignItems: 'center', 
          marginBottom: '1.5rem',
          flexWrap: 'wrap',
          gap: '0.5rem'
        }}>
          <h2 style={{ margin: 0 }}>Book Details</h2>
          <div style={{ display: 'flex', gap: '0.5rem' }}>
            <button
              type="button"
              onClick={expandAll}
              className="btn btn-secondary"
              style={{ fontSize: '0.8rem', padding: '0.5rem 1rem' }}
            >
              Expand All
            </button>
            <button
              type="button"
              onClick={collapseAll}
              className="btn btn-secondary"
              style={{ fontSize: '0.8rem', padding: '0.5rem 1rem' }}
            >
              Collapse All
            </button>
          </div>
        </div>

        {/* Render all categories */}
        {FIELD_CATEGORIES.map(category => renderCategory(category.key))}

        {/* Custom Fields Section */}
        <div style={{
          marginTop: '1rem',
          padding: '1rem',
          border: '2px dashed #cbd5e1',
          borderRadius: '8px',
          backgroundColor: '#f8fafc',
        }}>
          <h3 style={{ marginTop: 0, display: 'flex', alignItems: 'center', gap: '0.5rem' }}>
            <span>✨</span> Custom Fields
          </h3>
          <p style={{ fontSize: '0.875rem', color: '#64748b', marginBottom: '1rem' }}>
            Add your own custom fields to track additional information specific to your needs.
          </p>
          
          {Object.entries(customFields).map(([fieldName, fieldValue]) => (
            <div key={fieldName} style={{ 
              display: 'flex', 
              gap: '0.5rem', 
              marginBottom: '0.5rem',
              alignItems: 'center',
              backgroundColor: 'white',
              padding: '0.5rem',
              borderRadius: '4px',
            }}>
              <strong style={{ minWidth: '150px' }}>{fieldName}:</strong>
              <span style={{ flex: 1 }}>{String(fieldValue)}</span>
              <button
                type="button"
                onClick={() => removeCustomField(fieldName)}
                style={{
                  padding: '0.25rem 0.5rem',
                  backgroundColor: '#ef4444',
                  color: 'white',
                  border: 'none',
                  borderRadius: '4px',
                  cursor: 'pointer',
                  fontSize: '0.75rem',
                }}
              >
                Remove
              </button>
            </div>
          ))}
          
          <div style={{ display: 'flex', gap: '0.5rem', marginTop: '1rem' }}>
            <input
              type="text"
              placeholder="Field name"
              value={newCustomFieldName}
              onChange={(e) => setNewCustomFieldName(e.target.value)}
              style={{
                flex: 1,
                padding: '0.5rem',
                border: '1px solid #cbd5e1',
                borderRadius: '4px',
                fontSize: '0.875rem',
              }}
            />
            <input
              type="text"
              placeholder="Field value"
              value={newCustomFieldValue}
              onChange={(e) => setNewCustomFieldValue(e.target.value)}
              style={{
                flex: 1,
                padding: '0.5rem',
                border: '1px solid #cbd5e1',
                borderRadius: '4px',
                fontSize: '0.875rem',
              }}
            />
            <button
              type="button"
              onClick={addCustomField}
              disabled={!newCustomFieldName.trim()}
              style={{
                padding: '0.5rem 1rem',
                backgroundColor: newCustomFieldName.trim() ? '#10b981' : '#cbd5e1',
                color: 'white',
                border: 'none',
                borderRadius: '4px',
                cursor: newCustomFieldName.trim() ? 'pointer' : 'not-allowed',
                fontSize: '0.875rem',
                whiteSpace: 'nowrap',
              }}
            >
              + Add
            </button>
          </div>
        </div>

        {/* Spacer so content isn't hidden behind the sticky bar */}
        <div style={{ height: '5rem' }} />
      </form>

      {/* Sticky Action Bar – always visible at bottom of viewport */}
      <div className="sticky-action-bar">
        <button
          type="submit"
          form="add-book-form"
          className="btn btn-primary"
          disabled={isLoading || limitLine?.full}
          style={{ flex: 1 }}
          onClick={() => { scanNextRef.current = false }}
        >
          {isLoading ? 'Adding...' : 'Add Book'}
        </button>
        <button
          type="submit"
          form="add-book-form"
          className="btn btn-secondary"
          disabled={isLoading || limitLine?.full}
          onClick={() => { scanNextRef.current = true }}
          title="Save this book and open the camera for the next one"
        >
          Save &amp; scan next
        </button>
        <button
          type="button"
          className="btn btn-secondary"
          onClick={handleCancel}
          disabled={isLoading}
        >
          Cancel
        </button>
      </div>

      {/* Barcode Scanner Modal */}
      {showScanner && (
        <BarcodeScanner
          onScan={handleBarcodeScanned}
          onClose={() => setShowScanner(false)}
        />
      )}

      {/* Book Selection Modal */}
      {showBookSelection && searchResults.length > 0 && (
        <BookSelectionModal
          books={searchResults}
          onSelect={handleBookSelected}
          onEnterManually={handleEnterManually}
          onClose={() => {
            setShowBookSelection(false)
            setSearchResults([])
          }}
        />
      )}

      {/* Duplicate Comparison Modal */}
      {showDuplicateWarning && (
        <DuplicateComparison
          newBook={formData}
          existingBooks={existingDuplicates}
          matchReasons={duplicateMatches}
          onAddAnyway={() => {
            setShowDuplicateWarning(false)
            if (comparingFromBannerRef.current) {
              // Opened from the warning after a lookup: go back to the form to finish it
              addAnotherCopy()
            } else {
              duplicateAcceptedRef.current = true
              saveBook()
            }
          }}
          onCancel={() => setShowDuplicateWarning(false)}
          onViewExisting={(id) => {
            setShowDuplicateWarning(false)
            navigate(`/book/${id}`)
          }}
        />
      )}
    </div>
  )
}

export default AddBookPage
