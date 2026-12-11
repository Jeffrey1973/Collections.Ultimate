import { useDialogs } from '../components/Dialogs'
import { useState, useEffect, useLayoutEffect, useRef, type CSSProperties } from 'react'
import { createPortal } from 'react-dom'
import { useNavigate, useLocation } from 'react-router-dom'
import BookCard from '../components/BookCard.tsx'
import CardCatalogView from '../components/CardCatalogView.tsx'
import { Book } from '../api/books'
import { getItems, friendlyErrorMessage, getHouseholdLocations, mapSearchResultToBook, softDeleteItem, hardDeleteItem, getUserPreference, setUserPreference, updateItem, createHouseholdLocation, moveItemToHousehold } from '../api/backend'
import { useHousehold } from '../context/HouseholdContext'
import { useLibrary } from '../context/LibraryContext'
import { useIsPhone } from '../hooks/useIsPhone'
import { FIELD_DEFINITIONS, FIELD_CATEGORIES, type CategoryKey } from '../config/field-config'

// Default fields shown in list/grid/catalog views
const DEFAULT_DISPLAY_FIELDS = ['coverImage', 'author', 'publisher', 'publishedDate', 'isbn']

// Fields that don't make sense to show as columns (images, large text, internal IDs)
const EXCLUDED_DISPLAY_KEYS = new Set([
  'id', 'householdId', 'dateAdded', 'title', 'subtitle', // always shown separately
  'coverImageUrl', 'coverImageSmallThumbnail', 'coverImageThumbnail',
  'coverImageSmall', 'coverImageMedium', 'coverImageLarge', 'coverImageExtraLarge',
  'description', 'tableOfContents', 'excerpt', 'firstSentence', 'textSnippet', // too long for columns
  'etag', 'selfLink', 'contentVersion', // internal
])

// All choosable fields, grouped by category
const ALL_DISPLAY_FIELDS: { key: string; label: string; category: CategoryKey }[] = [
  // Special pseudo-field for cover image (not a raw URL column)
  { key: 'coverImage', label: 'Cover Image', category: 'images' },
  ...FIELD_DEFINITIONS
    .filter(f => !EXCLUDED_DISPLAY_KEYS.has(f.key as string))
    .map(f => ({ key: f.key as string, label: f.label, category: f.category }))
]

const STORAGE_KEY = 'library_display_fields'
const FILTERS_STORAGE_KEY = 'library_filters'
const SCROLL_BOOK_KEY = 'library_scroll_book_id'

interface SavedFilters {
  enrichment?: 'all' | 'enriched' | 'unenriched'
  verified?: 'all' | 'verified' | 'unverified'
  location?: string
  status?: string
  tag?: string
  subject?: string
  search?: string
}

function loadSavedFilters(): SavedFilters {
  try {
    const saved = localStorage.getItem(FILTERS_STORAGE_KEY)
    if (saved) return JSON.parse(saved)
  } catch { /* ignore */ }
  return {}
}

function loadSavedFields(): string[] {
  try {
    const saved = localStorage.getItem(STORAGE_KEY)
    if (saved) return JSON.parse(saved)
  } catch { /* ignore */ }
  return DEFAULT_DISPLAY_FIELDS
}

function LibraryPage() {
  const { notify } = useDialogs()
  const { selectedHousehold, households, isLoading: isLoadingHousehold, canEdit } = useHousehold()
  const { selectedLibrary, libraries } = useLibrary()
  const navigate = useNavigate()
  const isPhone = useIsPhone()
  const [books, setBooks] = useState<Book[]>([])
  const [totalCount, setTotalCount] = useState(0)
  const savedFilters = useRef(loadSavedFilters())
  const [searchQuery, setSearchQuery] = useState(savedFilters.current.search ?? '')
  const [isLoading, setIsLoading] = useState(true)
  const [isSearching, setIsSearching] = useState(false)
  const debounceRef = useRef<ReturnType<typeof setTimeout> | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [viewMode, setViewMode] = useState<'list' | 'grid'>('list')
  const [catalogPopover, setCatalogPopover] = useState<{ bookId: string; rect: DOMRect } | null>(null)
  const catalogTimeoutRef = useRef<ReturnType<typeof setTimeout> | null>(null)
  const [deleteTarget, setDeleteTarget] = useState<{ id: string; title: string } | null>(null)
  const [isDeleting, setIsDeleting] = useState(false)
  const [showPreviouslyOwned, setShowPreviouslyOwned] = useState(false)
  const [enrichmentFilter, setEnrichmentFilter] = useState<'all' | 'enriched' | 'unenriched'>(savedFilters.current.enrichment ?? 'all')
  const [verifiedFilter, setVerifiedFilter] = useState<'all' | 'verified' | 'unverified'>(savedFilters.current.verified ?? 'all')
  const [showSettings, setShowSettings] = useState(false)
  const [displayFields, setDisplayFields] = useState<string[]>(loadSavedFields)
  const [fieldSearch, setFieldSearch] = useState('')
  const [expandedCategories, setExpandedCategories] = useState<Set<string>>(new Set())

  // Filter panel state
  const [showFilters, setShowFilters] = useState(false)
  const [locationFilter, setLocationFilter] = useState<string>(savedFilters.current.location ?? '')
  const [statusFilter, setStatusFilter] = useState<string>(savedFilters.current.status ?? '')
  const [tagFilter, setTagFilter] = useState<string>(savedFilters.current.tag ?? '')
  const [subjectFilter, setSubjectFilter] = useState<string>(savedFilters.current.subject ?? '')
  const [locations, setLocations] = useState<{ id: string; name: string }[]>([])

  // Count active filters for badge
  const activeFilterCount = [
    enrichmentFilter !== 'all',
    verifiedFilter !== 'all',
    locationFilter !== '',
    statusFilter !== '',
    tagFilter.trim() !== '',
    subjectFilter.trim() !== '',
  ].filter(Boolean).length

  // Move-to-location dropdown
  const [moveLocationTarget, setMoveLocationTarget] = useState<{ bookId: string; bookTitle: string; rect: DOMRect } | null>(null)
  const [locationSearch, setLocationSearch] = useState('')
  const searchInputRef = useRef<HTMLInputElement>(null)
  const moveLocationRef = useRef<HTMLDivElement>(null)
  const locationSearchRef = useRef<HTMLInputElement>(null)

  // Move-to-library dropdown
  const [moveLibraryTarget, setMoveLibraryTarget] = useState<{ bookId: string; bookTitle: string; rect: DOMRect } | null>(null)
  const moveLibraryRef = useRef<HTMLDivElement>(null)

  // Move-to-household dropdown
  const [moveHouseholdTarget, setMoveHouseholdTarget] = useState<{ bookId: string; bookTitle: string; rect: DOMRect } | null>(null)
  const moveHouseholdRef = useRef<HTMLDivElement>(null)
  const [isMovingHousehold, setIsMovingHousehold] = useState(false)

  // New location modal
  const [showNewLocationModal, setShowNewLocationModal] = useState(false)
  const [newLocName, setNewLocName] = useState('')
  const [newLocDescription, setNewLocDescription] = useState('')
  const [newLocType, setNewLocType] = useState('shelf')
  const [isCreatingLocation, setIsCreatingLocation] = useState(false)

  // Batch operations
  const [batchAction, setBatchAction] = useState<'delete' | 'move-location' | 'move-library' | null>(null)
  const [batchConfirmText, setBatchConfirmText] = useState('')
  const [isBatchProcessing, setIsBatchProcessing] = useState(false)
  const [batchProgress, setBatchProgress] = useState<{ done: number; total: number; startedAt: number } | null>(null)
  const [batchLocationSearch, setBatchLocationSearch] = useState('')

  // Tools dropdown
  const [showToolsMenu, setShowToolsMenu] = useState(false)
  const toolsMenuRef = useRef<HTMLDivElement>(null)

  // Close move-location dropdown on outside click (skip when new-location modal is open)
  useEffect(() => {
    function handleClickOutside(e: MouseEvent) {
      if (showNewLocationModal) return
      if (moveLocationRef.current && !moveLocationRef.current.contains(e.target as Node)) {
        setMoveLocationTarget(null)
        setLocationSearch('')
      }
    }
    if (moveLocationTarget) {
      document.addEventListener('mousedown', handleClickOutside)
      return () => document.removeEventListener('mousedown', handleClickOutside)
    }
  }, [moveLocationTarget, showNewLocationModal])

  // Auto-focus search field when move-location dropdown opens
  useEffect(() => {
    if (moveLocationTarget && locationSearchRef.current) {
      setTimeout(() => locationSearchRef.current?.focus(), 50)
    }
  }, [moveLocationTarget])

  // Close move-library dropdown on outside click
  useEffect(() => {
    function handleClickOutside(e: MouseEvent) {
      if (moveLibraryRef.current && !moveLibraryRef.current.contains(e.target as Node)) {
        setMoveLibraryTarget(null)
      }
    }
    if (moveLibraryTarget) {
      document.addEventListener('mousedown', handleClickOutside)
      return () => document.removeEventListener('mousedown', handleClickOutside)
    }
  }, [moveLibraryTarget])

  // Close move-household dropdown on outside click
  useEffect(() => {
    function handleClickOutside(e: MouseEvent) {
      if (moveHouseholdRef.current && !moveHouseholdRef.current.contains(e.target as Node)) {
        setMoveHouseholdTarget(null)
      }
    }
    if (moveHouseholdTarget) {
      document.addEventListener('mousedown', handleClickOutside)
      return () => document.removeEventListener('mousedown', handleClickOutside)
    }
  }, [moveHouseholdTarget])

  // Close tools menu on outside click
  useEffect(() => {
    function handleClickOutside(e: MouseEvent) {
      if (toolsMenuRef.current && !toolsMenuRef.current.contains(e.target as Node)) {
        setShowToolsMenu(false)
      }
    }
    if (showToolsMenu) {
      document.addEventListener('mousedown', handleClickOutside)
      return () => document.removeEventListener('mousedown', handleClickOutside)
    }
  }, [showToolsMenu])

  // Persist display field choices (localStorage = fast, API = durable)
  const saveFieldsTimer = useRef<ReturnType<typeof setTimeout> | null>(null)
  const fieldsLoadedFromApi = useRef(false)
  useEffect(() => {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(displayFields))
    // Debounce API save (skip initial load from API to avoid writing back what we just read)
    if (fieldsLoadedFromApi.current) {
      if (saveFieldsTimer.current) clearTimeout(saveFieldsTimer.current)
      saveFieldsTimer.current = setTimeout(() => {
        setUserPreference('library_display_fields', displayFields).catch(() => {})
      }, 1000)
    }
  }, [displayFields])

  // Load display fields from API on mount (overrides localStorage)
  useEffect(() => {
    getUserPreference<string[]>('library_display_fields').then(saved => {
      if (saved && Array.isArray(saved)) {
        setDisplayFields(saved)
        localStorage.setItem(STORAGE_KEY, JSON.stringify(saved))
      }
      fieldsLoadedFromApi.current = true
    }).catch(() => { fieldsLoadedFromApi.current = true })
  }, [])

  // Persist filter choices (localStorage = fast, API = durable)
  const saveFiltersTimer = useRef<ReturnType<typeof setTimeout> | null>(null)
  const filtersLoadedFromApi = useRef(false)
  useEffect(() => {
    const filters: SavedFilters = {
      enrichment: enrichmentFilter !== 'all' ? enrichmentFilter : undefined,
      verified: verifiedFilter !== 'all' ? verifiedFilter : undefined,
      location: locationFilter || undefined,
      status: statusFilter || undefined,
      tag: tagFilter.trim() || undefined,
      subject: subjectFilter.trim() || undefined,
      search: searchQuery || undefined,
    }
    // Only store if there's at least one filter; otherwise remove the key
    const hasAny = Object.values(filters).some(v => v !== undefined)
    if (hasAny) {
      localStorage.setItem(FILTERS_STORAGE_KEY, JSON.stringify(filters))
    } else {
      localStorage.removeItem(FILTERS_STORAGE_KEY)
    }
    // Debounce API save
    if (filtersLoadedFromApi.current) {
      if (saveFiltersTimer.current) clearTimeout(saveFiltersTimer.current)
      saveFiltersTimer.current = setTimeout(() => {
        if (hasAny) {
          setUserPreference('library_filters', filters).catch(() => {})
        } else {
          setUserPreference('library_filters', null).catch(() => {})
        }
      }, 1000)
    }
  }, [enrichmentFilter, verifiedFilter, locationFilter, statusFilter, tagFilter, subjectFilter, searchQuery])

  // Load filter preferences from API on mount
  useEffect(() => {
    getUserPreference<SavedFilters>('library_filters').then(saved => {
      if (saved && typeof saved === 'object') {
        if (saved.enrichment) setEnrichmentFilter(saved.enrichment)
        if (saved.verified) setVerifiedFilter(saved.verified)
        if (saved.location) setLocationFilter(saved.location)
        if (saved.status) setStatusFilter(saved.status)
        if (saved.tag) setTagFilter(saved.tag)
        if (saved.subject) setSubjectFilter(saved.subject)
        if (saved.search) setSearchQuery(saved.search)
        localStorage.setItem(FILTERS_STORAGE_KEY, JSON.stringify(saved))
      }
      filtersLoadedFromApi.current = true
    }).catch(() => { filtersLoadedFromApi.current = true })
  }, [])

  const initialLoadDone = useRef(false)
  const pendingScrollRestore = useRef(true)

  // Restore scroll to last-viewed book once after initial book load renders
  useLayoutEffect(() => {
    if (!pendingScrollRestore.current || books.length === 0) return
    pendingScrollRestore.current = false
    const bookId = sessionStorage.getItem(SCROLL_BOOK_KEY)
    if (bookId) {
      // Wait for DOM to settle then scroll to the book's row
      requestAnimationFrame(() => {
        requestAnimationFrame(() => {
          const el = document.querySelector(`[data-book-id="${bookId}"]`)
          if (el) {
            el.scrollIntoView({ block: 'center', behavior: 'instant' })
          }
        })
      })
    }
  }, [books])

  // Re-load whenever the household changes OR when we navigate back to this page
  // (location.state?.refreshTs changes when AddBookPage/EditPage explicitly ask for a reload)
  const location = useLocation()
  const refreshTs = (location.state as any)?.refreshTs
  useEffect(() => {
    if (selectedHousehold) {
      initialLoadDone.current = true
      loadBooks()
      // Load locations for filter dropdown
      getHouseholdLocations(selectedHousehold.id)
        .then(setLocations)
        .catch(() => setLocations([]))
    }
  }, [selectedHousehold, selectedLibrary?.id, refreshTs])

  // Debounced search: fires 300ms after the user stops typing (skip initial mount)
  const searchMountSkipped = useRef(false)
  useEffect(() => {
    if (!selectedHousehold || !initialLoadDone.current) return
    if (!searchMountSkipped.current) { searchMountSkipped.current = true; return }
    if (debounceRef.current) clearTimeout(debounceRef.current)
    setIsSearching(true)
    debounceRef.current = setTimeout(() => {
      loadBooks()
    }, 300)
    return () => { if (debounceRef.current) clearTimeout(debounceRef.current) }
  }, [searchQuery])

  // Reload when server-side filters change (skip initial mount)
  const filtersMountSkipped = useRef(false)
  useEffect(() => {
    if (!filtersMountSkipped.current) { filtersMountSkipped.current = true; return }
    if (selectedHousehold && initialLoadDone.current) loadBooks()
  }, [enrichmentFilter, verifiedFilter, locationFilter, statusFilter])

  async function loadBooks() {
    if (!selectedHousehold) return
    
    try {
      setIsLoading(true)
      setError(null)
      
      // Build server-side filter params
      const verified = verifiedFilter === 'verified' ? 'true' : verifiedFilter === 'unverified' ? 'false' : undefined
      const enriched = enrichmentFilter === 'enriched' ? 'true' : enrichmentFilter === 'unenriched' ? 'false' : undefined
      const result = await getItems(selectedHousehold.id, { 
        q: searchQuery || undefined,
        verified,
        enriched,
        locationId: locationFilter || undefined,
        libraryId: selectedLibrary?.id || undefined,
        status: statusFilter || undefined,
        tag: tagFilter.trim() || undefined,
        subject: subjectFilter.trim() || undefined,
        take: 500,
      })
      
      setTotalCount(result.totalCount)
      // Map search results to Book objects — the list endpoint now includes tags/subjects
      const mappedBooks: Book[] = result.items.map(mapSearchResultToBook)
      
      setBooks(mappedBooks)
    } catch (err) {
      setError(friendlyErrorMessage(err, "We couldn't load your books. Please try again."))
      console.error('Failed to load books:', err)
    } finally {
      setIsLoading(false)
      setIsSearching(false)
    }
  }

  function handleSearch(e: React.FormEvent) {
    e.preventDefault()
    // Immediate search on Enter key
    if (debounceRef.current) clearTimeout(debounceRef.current)
    loadBooks()
  }

  // Filter books based on ownership status (Previously Owned/Deleted are client-side; enriched/verified are server-side)
  const activeBooks = books.filter(b => (b as any).status !== 'Previously Owned' && (b as any).status !== 'Deleted')
  const previouslyOwned = books.filter(b => (b as any).status === 'Previously Owned')
  const displayedBooks = showPreviouslyOwned ? previouslyOwned : activeBooks
  const catalogPopoverBook = catalogPopover ? displayedBooks.find(b => b.id === catalogPopover.bookId) ?? books.find(b => b.id === catalogPopover.bookId) : null

  async function handleSoftDelete(bookId: string) {
    try {
      setIsDeleting(true)
      await softDeleteItem(bookId)
      setDeleteTarget(null)
      loadBooks()
    } catch (err) {
      console.error('Soft delete failed:', err)
      notify("We couldn't mark this book as previously owned. Please try again.")
    } finally {
      setIsDeleting(false)
    }
  }

  async function handleHardDelete(bookId: string) {
    try {
      setIsDeleting(true)
      await hardDeleteItem(bookId)
      setDeleteTarget(null)
      loadBooks()
    } catch (err) {
      console.error('Hard delete failed:', err)
      notify("We couldn't delete this book. Please try again.")
    } finally {
      setIsDeleting(false)
    }
  }

  async function handleMoveToLocation(bookId: string, locationId: string) {
    try {
      await updateItem(bookId, { locationId })
      setMoveLocationTarget(null)
      setLocationSearch('')
      loadBooks()
    } catch (err) {
      console.error('Move to location failed:', err)
      notify("We couldn't move this book to that location. Please try again.")
    }
  }

  async function handleMoveToLibrary(bookId: string, libraryId: string | null) {
    try {
      await updateItem(bookId, { libraryId })
      setMoveLibraryTarget(null)
      loadBooks()
    } catch (err) {
      console.error('Move to library failed:', err)
      notify("We couldn't move this book to that library. Please try again.")
    }
  }

  async function handleMoveToHousehold(bookId: string, targetHouseholdId: string, targetName: string) {
    try {
      setIsMovingHousehold(true)
      await moveItemToHousehold(bookId, targetHouseholdId)
      setMoveHouseholdTarget(null)
      loadBooks()
    } catch (err) {
      console.error('Move to household failed:', err)
      notify(`We couldn't move this book to ${targetName}. Please try again.`)
    } finally {
      setIsMovingHousehold(false)
    }
  }

  async function handleCreateAndMoveToLocation(bookId: string) {
    if (!selectedHousehold || !newLocName.trim()) return
    try {
      setIsCreatingLocation(true)
      const created = await createHouseholdLocation(selectedHousehold.id, newLocName.trim())
      // Refresh locations list
      const updatedLocs = await getHouseholdLocations(selectedHousehold.id)
      setLocations(updatedLocs)
      // Move the book to the new location BEFORE closing modals
      await updateItem(bookId, { locationId: created.id })
      // Now close everything and reload
      setShowNewLocationModal(false)
      setNewLocName('')
      setNewLocDescription('')
      setNewLocType('shelf')
      setMoveLocationTarget(null)
      setLocationSearch('')
      loadBooks()
    } catch (err: any) {
      notify(err.message || "We couldn't add this location. Please try again.")
    } finally {
      setIsCreatingLocation(false)
    }
  }

  // ── Batch operations ──────────────────────────────────────────────────────
  const hasActiveFilters = activeFilterCount > 0 || searchQuery.trim() !== ''

  async function handleBatchSoftDelete(bookIds: string[]) {
    setIsBatchProcessing(true)
    setBatchProgress({ done: 0, total: bookIds.length, startedAt: Date.now() })
    let failed = 0
    for (let i = 0; i < bookIds.length; i++) {
      try {
        await softDeleteItem(bookIds[i])
      } catch { failed++ }
      setBatchProgress({ done: i + 1, total: bookIds.length })
    }
    setIsBatchProcessing(false)
    setBatchProgress(null)
    setBatchAction(null)
    setBatchConfirmText('')
    loadBooks()
    if (failed > 0) notify(`${failed} of ${bookIds.length} books couldn't be updated. Please try those again.`)
  }

  async function handleBatchHardDelete(bookIds: string[]) {
    setIsBatchProcessing(true)
    setBatchProgress({ done: 0, total: bookIds.length, startedAt: Date.now() })
    let failed = 0
    for (let i = 0; i < bookIds.length; i++) {
      try {
        await hardDeleteItem(bookIds[i])
      } catch { failed++ }
      setBatchProgress({ done: i + 1, total: bookIds.length })
    }
    setIsBatchProcessing(false)
    setBatchProgress(null)
    setBatchAction(null)
    setBatchConfirmText('')
    loadBooks()
    if (failed > 0) notify(`${failed} of ${bookIds.length} books couldn't be deleted. Please try those again.`)
  }

  async function handleBatchMoveToLocation(bookIds: string[], locationId: string) {
    setIsBatchProcessing(true)
    setBatchProgress({ done: 0, total: bookIds.length, startedAt: Date.now() })
    let failed = 0
    for (let i = 0; i < bookIds.length; i++) {
      try {
        await updateItem(bookIds[i], { locationId })
      } catch { failed++ }
      setBatchProgress({ done: i + 1, total: bookIds.length })
    }
    setIsBatchProcessing(false)
    setBatchProgress(null)
    setBatchAction(null)
    setBatchLocationSearch('')
    loadBooks()
    if (failed > 0) notify(`${failed} of ${bookIds.length} books couldn't be moved. Please try those again.`)
  }

  async function handleBatchMoveToLibrary(bookIds: string[], libraryId: string) {
    setIsBatchProcessing(true)
    setBatchProgress({ done: 0, total: bookIds.length, startedAt: Date.now() })
    let failed = 0
    for (let i = 0; i < bookIds.length; i++) {
      try {
        await updateItem(bookIds[i], { libraryId })
      } catch { failed++ }
      setBatchProgress({ done: i + 1, total: bookIds.length })
    }
    setIsBatchProcessing(false)
    setBatchProgress(null)
    setBatchAction(null)
    loadBooks()
    if (failed > 0) notify(`${failed} of ${bookIds.length} books couldn't be moved. Please try those again.`)
  }

  // Show loading state while households are loading
  if (isLoadingHousehold || !selectedHousehold) {
    return (
      <div>
        <div className="page-header">
          <h1 className="page-title">My Library</h1>
        </div>
        <div style={{ padding: '2rem', textAlign: 'center' }}>
          {isLoadingHousehold ? 'Loading...' : 'No household selected'}
        </div>
      </div>
    )
  }

  return (
    <div>
      <div className="page-header">
        <h1 className="page-title">My Library</h1>
        <p className="page-subtitle">
          {searchQuery
            ? `${activeBooks.length} book${activeBooks.length !== 1 ? 's' : ''} found`
            : totalCount > activeBooks.length
              ? `Showing ${activeBooks.length} of ${totalCount.toLocaleString()} book${totalCount !== 1 ? 's' : ''} in your collection`
              : `${totalCount.toLocaleString()} book${totalCount !== 1 ? 's' : ''} in your collection`}
          {activeFilterCount > 0 && (
            <span style={{ marginLeft: '0.5rem', fontSize: '0.8rem', color: '#2563eb', fontWeight: 500 }}>
              ({activeFilterCount} filter{activeFilterCount !== 1 ? 's' : ''} active)
            </span>
          )}
          {previouslyOwned.length > 0 && (
            <button
              onClick={() => setShowPreviouslyOwned(!showPreviouslyOwned)}
              style={{
                marginLeft: '1rem', padding: '0.2rem 0.6rem', borderRadius: '12px',
                border: '1px solid #d1d5db', fontSize: '0.8rem', cursor: 'pointer',
                backgroundColor: showPreviouslyOwned ? '#fef3c7' : '#f8fafc',
                color: showPreviouslyOwned ? '#92400e' : '#64748b', fontWeight: 500,
              }}
            >
              📦 {previouslyOwned.length} previously owned {showPreviouslyOwned ? '(showing)' : ''}
            </button>
          )}
        </p>
      </div>

      <form onSubmit={handleSearch} className="search-bar">
        <div style={{ position: 'relative', flex: 1 }}>
          <input
            ref={searchInputRef}
            type="text"
            className="search-input"
            placeholder="Search by title, author, ISBN..."
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
            style={{ width: '100%', paddingRight: '2.5rem' }}
          />
          {isSearching && (
            <span style={{
              position: 'absolute', right: '0.75rem', top: '50%', transform: 'translateY(-50%)',
              fontSize: '0.85rem', color: '#94a3b8', animation: 'spin 1s linear infinite',
            }}>⟳</span>
          )}
          {!isSearching && searchQuery && (
            <button
              type="button"
              onClick={() => { setSearchQuery(''); searchInputRef.current?.focus(); }}
              style={{
                position: 'absolute', right: '0.75rem', top: '50%', transform: 'translateY(-50%)',
                background: 'none', border: 'none', cursor: 'pointer',
                fontSize: '1rem', color: '#94a3b8', padding: 0, lineHeight: 1,
              }}
              title="Clear search"
            >✕</button>
          )}
        </div>
        <button 
          type="button" 
          className="btn btn-secondary"
          onClick={() => setViewMode(viewMode === 'list' ? 'grid' : 'list')}
        >
          {viewMode === 'list' ? '📋 List' : '📚 Grid'}
        </button>
        <button 
          type="button" 
          className="btn btn-secondary"
          onClick={() => setShowSettings(!showSettings)}
          style={{
            backgroundColor: showSettings ? '#eff6ff' : undefined,
            borderColor: showSettings ? '#93c5fd' : undefined,
            color: showSettings ? '#2563eb' : undefined,
          }}
        >
          ⚙️ Display
        </button>
        <button
          type="button"
          className="btn btn-secondary"
          onClick={() => setShowFilters(!showFilters)}
          style={{
            position: 'relative',
            backgroundColor: activeFilterCount > 0 ? '#eff6ff' : undefined,
            borderColor: activeFilterCount > 0 ? '#93c5fd' : undefined,
            color: activeFilterCount > 0 ? '#2563eb' : undefined,
          }}
        >
          🔍 Filters{activeFilterCount > 0 && (
            <span style={{
              position: 'absolute', top: '-6px', right: '-6px',
              width: '18px', height: '18px', borderRadius: '50%',
              backgroundColor: '#2563eb', color: 'white',
              fontSize: '0.65rem', fontWeight: 700,
              display: 'flex', alignItems: 'center', justifyContent: 'center',
            }}>{activeFilterCount}</span>
          )}
        </button>
          {canEdit && <div ref={toolsMenuRef} style={{ position: 'relative' }}>
            <button
              type="button"
              className="btn btn-secondary"
              onClick={() => setShowToolsMenu(!showToolsMenu)}
            >
              🛠 Tools ▾
            </button>
            {showToolsMenu && (
              <div style={{
                position: 'absolute', right: 0, top: 'calc(100% + 4px)', zIndex: 50,
                backgroundColor: 'white', borderRadius: '8px', boxShadow: '0 4px 16px rgba(0,0,0,0.15)',
                border: '1px solid #e2e8f0', minWidth: '220px', overflow: 'hidden',
              }}>
                <div style={{ padding: '0.35rem 0.75rem', fontSize: '0.7rem', fontWeight: 600, color: '#94a3b8', textTransform: 'uppercase', letterSpacing: '0.05em' }}>
                  Maintenance
                </div>
                <button
                  onClick={() => { setShowToolsMenu(false); navigate('/enrich') }}
                  style={{
                    display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                    padding: '0.6rem 0.75rem', border: 'none', background: 'none',
                    cursor: 'pointer', fontSize: '0.9rem', textAlign: 'left', color: '#334155',
                  }}
                  onMouseEnter={(e) => (e.currentTarget.style.backgroundColor = '#f1f5f9')}
                  onMouseLeave={(e) => (e.currentTarget.style.backgroundColor = 'transparent')}
                >
                  <span>✦</span> Enrich Books
                </button>
                <button
                  onClick={() => { setShowToolsMenu(false); navigate('/duplicates') }}
                  style={{
                    display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                    padding: '0.6rem 0.75rem', border: 'none', background: 'none',
                    cursor: 'pointer', fontSize: '0.9rem', textAlign: 'left', color: '#334155',
                  }}
                  onMouseEnter={(e) => (e.currentTarget.style.backgroundColor = '#f1f5f9')}
                  onMouseLeave={(e) => (e.currentTarget.style.backgroundColor = 'transparent')}
                >
                  <span>🔄</span> Review Duplicates
                </button>
              </div>
            )}
          </div>}
      </form>

      {/* Filter Panel */}
      {showFilters && (
        <div style={{
          backgroundColor: 'white',
          padding: '1.25rem',
          borderRadius: '8px',
          marginBottom: '1rem',
          boxShadow: '0 1px 3px rgba(0,0,0,0.1)',
          border: '1px solid #e2e8f0',
        }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '1rem' }}>
            <h3 style={{ fontSize: '0.95rem', fontWeight: 600, color: '#334155', margin: 0 }}>
              🔍 Search Filters
            </h3>
            {activeFilterCount > 0 && (
              <button
                onClick={() => {
                  setEnrichmentFilter('all')
                  setVerifiedFilter('all')
                  setLocationFilter('')
                  setStatusFilter('')
                  setTagFilter('')
                  setSubjectFilter('')
                }}
                style={{
                  padding: '0.3rem 0.75rem', borderRadius: '6px',
                  border: '1px solid #fca5a5', backgroundColor: '#fef2f2',
                  color: '#dc2626', fontSize: '0.8rem', fontWeight: 500,
                  cursor: 'pointer',
                }}
              >
                Clear All Filters
              </button>
            )}
          </div>

          <div style={{
            display: 'grid',
            gridTemplateColumns: 'repeat(auto-fill, minmax(200px, 1fr))',
            gap: '0.75rem',
          }}>
            {/* Location filter */}
            <div>
              <label style={{ display: 'block', fontSize: '0.75rem', fontWeight: 600, color: '#64748b', marginBottom: '0.3rem', textTransform: 'uppercase', letterSpacing: '0.03em' }}>
                📍 Location
              </label>
              <select
                value={locationFilter}
                onChange={(e) => setLocationFilter(e.target.value)}
                style={{
                  width: '100%', padding: '0.5rem 0.6rem', borderRadius: '6px',
                  border: `1px solid ${locationFilter ? '#93c5fd' : '#e2e8f0'}`,
                  fontSize: '0.85rem', backgroundColor: locationFilter ? '#eff6ff' : 'white',
                  color: '#334155', outline: 'none', cursor: 'pointer',
                }}
              >
                <option value="">All Locations</option>
                <option value="none">No Location</option>
                {locations.map(loc => (
                  <option key={loc.id} value={loc.id}>{loc.name}</option>
                ))}
              </select>
            </div>

            {/* Status filter */}
            <div>
              <label style={{ display: 'block', fontSize: '0.75rem', fontWeight: 600, color: '#64748b', marginBottom: '0.3rem', textTransform: 'uppercase', letterSpacing: '0.03em' }}>
                📋 Status
              </label>
              <select
                value={statusFilter}
                onChange={(e) => setStatusFilter(e.target.value)}
                style={{
                  width: '100%', padding: '0.5rem 0.6rem', borderRadius: '6px',
                  border: `1px solid ${statusFilter ? '#93c5fd' : '#e2e8f0'}`,
                  fontSize: '0.85rem', backgroundColor: statusFilter ? '#eff6ff' : 'white',
                  color: '#334155', outline: 'none', cursor: 'pointer',
                }}
              >
                <option value="">All Statuses</option>
                <option value="Owned">Owned</option>
                <option value="Previously Owned">Previously Owned</option>
                <option value="Wishlist">Wishlist</option>
                <option value="On Loan">On Loan</option>
                <option value="Borrowed">Borrowed</option>
              </select>
            </div>

            {/* Enrichment filter */}
            <div>
              <label style={{ display: 'block', fontSize: '0.75rem', fontWeight: 600, color: '#64748b', marginBottom: '0.3rem', textTransform: 'uppercase', letterSpacing: '0.03em' }}>
                ✦ Enrichment
              </label>
              <select
                value={enrichmentFilter}
                onChange={(e) => setEnrichmentFilter(e.target.value as any)}
                style={{
                  width: '100%', padding: '0.5rem 0.6rem', borderRadius: '6px',
                  border: `1px solid ${enrichmentFilter !== 'all' ? '#93c5fd' : '#e2e8f0'}`,
                  fontSize: '0.85rem', backgroundColor: enrichmentFilter !== 'all' ? '#eff6ff' : 'white',
                  color: '#334155', outline: 'none', cursor: 'pointer',
                }}
              >
                <option value="all">All</option>
                <option value="enriched">Enriched Only</option>
                <option value="unenriched">Unenriched Only</option>
              </select>
            </div>

            {/* Verification filter */}
            <div>
              <label style={{ display: 'block', fontSize: '0.75rem', fontWeight: 600, color: '#64748b', marginBottom: '0.3rem', textTransform: 'uppercase', letterSpacing: '0.03em' }}>
                ✓ Verification
              </label>
              <select
                value={verifiedFilter}
                onChange={(e) => setVerifiedFilter(e.target.value as any)}
                style={{
                  width: '100%', padding: '0.5rem 0.6rem', borderRadius: '6px',
                  border: `1px solid ${verifiedFilter !== 'all' ? '#93c5fd' : '#e2e8f0'}`,
                  fontSize: '0.85rem', backgroundColor: verifiedFilter !== 'all' ? '#eff6ff' : 'white',
                  color: '#334155', outline: 'none', cursor: 'pointer',
                }}
              >
                <option value="all">All</option>
                <option value="verified">Verified Only</option>
                <option value="unverified">Unverified Only</option>
              </select>
            </div>

            {/* Tag filter */}
            <div>
              <label style={{ display: 'block', fontSize: '0.75rem', fontWeight: 600, color: '#64748b', marginBottom: '0.3rem', textTransform: 'uppercase', letterSpacing: '0.03em' }}>
                🏷️ Tag
              </label>
              <div style={{ position: 'relative' }}>
                <input
                  type="text"
                  placeholder="e.g. fiction, classic..."
                  value={tagFilter}
                  onChange={(e) => setTagFilter(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter') {
                      e.preventDefault()
                      loadBooks()
                    }
                  }}
                  style={{
                    width: '100%', padding: '0.5rem 0.6rem', borderRadius: '6px',
                    border: `1px solid ${tagFilter.trim() ? '#93c5fd' : '#e2e8f0'}`,
                    fontSize: '0.85rem', backgroundColor: tagFilter.trim() ? '#eff6ff' : 'white',
                    color: '#334155', outline: 'none', boxSizing: 'border-box',
                  }}
                />
                {tagFilter && (
                  <button
                    type="button"
                    onClick={() => { setTagFilter(''); loadBooks() }}
                    style={{
                      position: 'absolute', right: '6px', top: '50%', transform: 'translateY(-50%)',
                      background: 'none', border: 'none', cursor: 'pointer',
                      fontSize: '0.85rem', color: '#94a3b8', padding: 0,
                    }}
                  >✕</button>
                )}
              </div>
            </div>

            {/* Subject filter */}
            <div>
              <label style={{ display: 'block', fontSize: '0.75rem', fontWeight: 600, color: '#64748b', marginBottom: '0.3rem', textTransform: 'uppercase', letterSpacing: '0.03em' }}>
                📚 Subject
              </label>
              <div style={{ position: 'relative' }}>
                <input
                  type="text"
                  placeholder="e.g. history, science..."
                  value={subjectFilter}
                  onChange={(e) => setSubjectFilter(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter') {
                      e.preventDefault()
                      loadBooks()
                    }
                  }}
                  style={{
                    width: '100%', padding: '0.5rem 0.6rem', borderRadius: '6px',
                    border: `1px solid ${subjectFilter.trim() ? '#93c5fd' : '#e2e8f0'}`,
                    fontSize: '0.85rem', backgroundColor: subjectFilter.trim() ? '#eff6ff' : 'white',
                    color: '#334155', outline: 'none', boxSizing: 'border-box',
                  }}
                />
                {subjectFilter && (
                  <button
                    type="button"
                    onClick={() => { setSubjectFilter(''); loadBooks() }}
                    style={{
                      position: 'absolute', right: '6px', top: '50%', transform: 'translateY(-50%)',
                      background: 'none', border: 'none', cursor: 'pointer',
                      fontSize: '0.85rem', color: '#94a3b8', padding: 0,
                    }}
                  >✕</button>
                )}
              </div>
            </div>
          </div>

          <p style={{ marginTop: '0.75rem', fontSize: '0.75rem', color: '#94a3b8', margin: '0.75rem 0 0 0' }}>
            💡 Tip: Add filters to narrow results. Dropdowns apply instantly; press Enter for tag/subject text filters.
          </p>
        </div>
      )}

      {/* Active Filter Chips */}
      {activeFilterCount > 0 && !showFilters && (
        <div style={{
          display: 'flex', flexWrap: 'wrap', gap: '0.4rem', marginBottom: '0.75rem', alignItems: 'center',
        }}>
          <span style={{ fontSize: '0.75rem', color: '#94a3b8', fontWeight: 500 }}>Filters:</span>
          {locationFilter && (
            <button onClick={() => setLocationFilter('')} style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem', padding: '0.2rem 0.5rem', borderRadius: '12px', border: '1px solid #93c5fd', backgroundColor: '#eff6ff', color: '#2563eb', fontSize: '0.75rem', fontWeight: 500, cursor: 'pointer' }}>
              📍 {locationFilter === 'none' ? 'No Location' : (locations.find(l => l.id === locationFilter)?.name || 'Location')} ✕
            </button>
          )}
          {statusFilter && (
            <button onClick={() => setStatusFilter('')} style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem', padding: '0.2rem 0.5rem', borderRadius: '12px', border: '1px solid #93c5fd', backgroundColor: '#eff6ff', color: '#2563eb', fontSize: '0.75rem', fontWeight: 500, cursor: 'pointer' }}>
              📋 {statusFilter} ✕
            </button>
          )}
          {enrichmentFilter !== 'all' && (
            <button onClick={() => setEnrichmentFilter('all')} style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem', padding: '0.2rem 0.5rem', borderRadius: '12px', border: '1px solid #93c5fd', backgroundColor: enrichmentFilter === 'enriched' ? '#dcfce7' : '#fef2f2', color: enrichmentFilter === 'enriched' ? '#16a34a' : '#dc2626', fontSize: '0.75rem', fontWeight: 500, cursor: 'pointer' }}>
              ✦ {enrichmentFilter === 'enriched' ? 'Enriched' : 'Unenriched'} ✕
            </button>
          )}
          {verifiedFilter !== 'all' && (
            <button onClick={() => setVerifiedFilter('all')} style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem', padding: '0.2rem 0.5rem', borderRadius: '12px', border: '1px solid #93c5fd', backgroundColor: verifiedFilter === 'verified' ? '#dbeafe' : '#fef2f2', color: verifiedFilter === 'verified' ? '#2563eb' : '#dc2626', fontSize: '0.75rem', fontWeight: 500, cursor: 'pointer' }}>
              ✓ {verifiedFilter === 'verified' ? 'Verified' : 'Unverified'} ✕
            </button>
          )}
          {tagFilter.trim() && (
            <button onClick={() => { setTagFilter(''); loadBooks() }} style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem', padding: '0.2rem 0.5rem', borderRadius: '12px', border: '1px solid #93c5fd', backgroundColor: '#eff6ff', color: '#2563eb', fontSize: '0.75rem', fontWeight: 500, cursor: 'pointer' }}>
              🏷️ {tagFilter} ✕
            </button>
          )}
          {subjectFilter.trim() && (
            <button onClick={() => { setSubjectFilter(''); loadBooks() }} style={{ display: 'inline-flex', alignItems: 'center', gap: '0.25rem', padding: '0.2rem 0.5rem', borderRadius: '12px', border: '1px solid #93c5fd', backgroundColor: '#eff6ff', color: '#2563eb', fontSize: '0.75rem', fontWeight: 500, cursor: 'pointer' }}>
              📚 {subjectFilter} ✕
            </button>
          )}
          <button
            onClick={() => {
              setEnrichmentFilter('all')
              setVerifiedFilter('all')
              setLocationFilter('')
              setStatusFilter('')
              setTagFilter('')
              setSubjectFilter('')
            }}
            style={{
              padding: '0.2rem 0.5rem', borderRadius: '12px',
              border: '1px solid #fca5a5', backgroundColor: '#fef2f2',
              color: '#dc2626', fontSize: '0.75rem', fontWeight: 500,
              cursor: 'pointer',
            }}
          >
            Clear All
          </button>
        </div>
      )}

      {/* Display Settings */}
      {showSettings && (
        <div style={{
          backgroundColor: 'white',
          padding: '1.5rem',
          borderRadius: '8px',
          marginBottom: '1.5rem',
          boxShadow: '0 1px 3px rgba(0,0,0,0.1)',
        }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '1rem' }}>
            <h3 style={{ fontSize: '1rem', fontWeight: 600 }}>
              Display Fields ({displayFields.length} selected)
            </h3>
            <div style={{ display: 'flex', gap: '0.5rem' }}>
              <button
                className="btn btn-secondary"
                style={{ padding: '0.4rem 0.75rem', fontSize: '0.8rem' }}
                onClick={() => setDisplayFields(DEFAULT_DISPLAY_FIELDS)}
              >
                Reset to Default
              </button>
              <button
                className="btn btn-secondary"
                style={{ padding: '0.4rem 0.75rem', fontSize: '0.8rem' }}
                onClick={() => setDisplayFields([])}
              >
                Clear All
              </button>
            </div>
          </div>

          {/* Search filter for fields */}
          <input
            type="text"
            placeholder="Search fields..."
            value={fieldSearch}
            onChange={(e) => setFieldSearch(e.target.value)}
            style={{
              width: '100%',
              padding: '0.5rem 0.75rem',
              border: '1px solid #e2e8f0',
              borderRadius: '6px',
              fontSize: '0.875rem',
              marginBottom: '1rem',
              outline: 'none',
            }}
          />

          {/* Currently selected fields (reorderable summary) */}
          {displayFields.length > 0 && (
            <div style={{ marginBottom: '1rem' }}>
              <div style={{ fontSize: '0.8rem', color: '#64748b', marginBottom: '0.35rem', fontWeight: 500 }}>
                Active columns (in order):
              </div>
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.35rem' }}>
                {displayFields.map((key) => {
                  const def = ALL_DISPLAY_FIELDS.find(f => f.key === key)
                  return (
                    <span
                      key={key}
                      style={{
                        display: 'inline-flex',
                        alignItems: 'center',
                        gap: '0.3rem',
                        background: '#dbeafe',
                        color: '#1e40af',
                        fontSize: '0.75rem',
                        fontWeight: 500,
                        padding: '0.2rem 0.5rem',
                        borderRadius: 9999,
                      }}
                    >
                      {def?.label ?? key}
                      <button
                        onClick={() => setDisplayFields(displayFields.filter(f => f !== key))}
                        style={{
                          background: 'none',
                          border: 'none',
                          cursor: 'pointer',
                          color: '#1e40af',
                          fontSize: '0.85rem',
                          padding: 0,
                          lineHeight: 1,
                        }}
                      >
                        ×
                      </button>
                    </span>
                  )
                })}
              </div>
            </div>
          )}

          {/* Field categories */}
          {FIELD_CATEGORIES
            .filter(cat => {
              const fieldsInCat = ALL_DISPLAY_FIELDS.filter(f => f.category === cat.key)
              if (fieldsInCat.length === 0) return false
              if (!fieldSearch.trim()) return true
              const q = fieldSearch.toLowerCase()
              return fieldsInCat.some(f => f.label.toLowerCase().includes(q) || f.key.toLowerCase().includes(q))
            })
            .map(cat => {
              const fieldsInCat = ALL_DISPLAY_FIELDS
                .filter(f => f.category === cat.key)
                .filter(f => {
                  if (!fieldSearch.trim()) return true
                  const q = fieldSearch.toLowerCase()
                  return f.label.toLowerCase().includes(q) || f.key.toLowerCase().includes(q)
                })
              const selectedInCat = fieldsInCat.filter(f => displayFields.includes(f.key)).length
              const isExpanded = expandedCategories.has(cat.key) || fieldSearch.trim().length > 0

              return (
                <div key={cat.key} style={{ marginBottom: '0.5rem' }}>
                  <button
                    onClick={() => {
                      const next = new Set(expandedCategories)
                      if (next.has(cat.key)) next.delete(cat.key)
                      else next.add(cat.key)
                      setExpandedCategories(next)
                    }}
                    style={{
                      width: '100%',
                      display: 'flex',
                      alignItems: 'center',
                      gap: '0.5rem',
                      padding: '0.5rem 0.5rem',
                      background: selectedInCat > 0 ? '#f0f9ff' : '#f8fafc',
                      border: '1px solid #e2e8f0',
                      borderRadius: '6px',
                      cursor: 'pointer',
                      fontSize: '0.875rem',
                      fontWeight: 500,
                      color: '#334155',
                      textAlign: 'left' as const,
                    }}
                  >
                    <span>{isExpanded ? '▼' : '▶'}</span>
                    <span>{cat.icon} {cat.label}</span>
                    <span style={{ marginLeft: 'auto', fontSize: '0.75rem', color: '#64748b' }}>
                      {selectedInCat}/{fieldsInCat.length}
                    </span>
                  </button>

                  {isExpanded && (
                    <div style={{
                      display: 'flex',
                      flexWrap: 'wrap',
                      gap: '0.5rem 1rem',
                      padding: '0.5rem 0.75rem 0.5rem 1.75rem',
                    }}>
                      {fieldsInCat.map(field => (
                        <label
                          key={field.key}
                          style={{
                            display: 'flex',
                            alignItems: 'center',
                            gap: '0.4rem',
                            cursor: 'pointer',
                            fontSize: '0.8rem',
                            minWidth: '140px',
                          }}
                        >
                          <input
                            type="checkbox"
                            checked={displayFields.includes(field.key)}
                            onChange={(e) => {
                              if (e.target.checked) {
                                setDisplayFields([...displayFields, field.key])
                              } else {
                                setDisplayFields(displayFields.filter(f => f !== field.key))
                              }
                            }}
                            style={{ cursor: 'pointer' }}
                          />
                          {field.label}
                        </label>
                      ))}
                    </div>
                  )}
                </div>
              )
            })}
        </div>
      )}

      {/* Batch Action Bar — shown when filters/search produce a subset */}
      {canEdit && hasActiveFilters && !showPreviouslyOwned && displayedBooks.length > 0 && !isLoading && (
        <div style={{
          display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: '0.75rem',
          padding: '0.75rem 1rem', marginBottom: '0.75rem',
          backgroundColor: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '8px',
        }}>
          <span style={{ fontSize: '0.85rem', color: '#475569', fontWeight: 500 }}>
            ⚡ <strong>{displayedBooks.length}</strong> book{displayedBooks.length !== 1 ? 's' : ''} match current filters
          </span>
          <div style={{ display: 'flex', gap: '0.5rem', marginLeft: 'auto', flexWrap: 'wrap' }}>
            <button
              onClick={() => { setBatchAction('move-location'); setBatchLocationSearch('') }}
              className="btn btn-secondary"
              style={{ padding: '0.35rem 0.75rem', fontSize: '0.8rem' }}
            >
              📍 Move All to Location
            </button>
            {libraries.length > 1 && (
              <button
                onClick={() => setBatchAction('move-library')}
                className="btn btn-secondary"
                style={{ padding: '0.35rem 0.75rem', fontSize: '0.8rem' }}
              >
                📚 Move All to Library
              </button>
            )}
            <button
              onClick={() => { setBatchAction('delete'); setBatchConfirmText('') }}
              className="btn btn-secondary"
              style={{
                padding: '0.35rem 0.75rem', fontSize: '0.8rem',
                borderColor: '#fca5a5', color: '#dc2626', backgroundColor: '#fef2f2',
              }}
            >
              🗑️ Delete All
            </button>
          </div>
        </div>
      )}

      {isLoading && books.length === 0 && (
        <div className="loading">
          Loading books...
        </div>
      )}

      {error && (
        <div className="empty-state">
          <div className="empty-state-icon">⚠️</div>
          <p>{error}</p>
          <button onClick={loadBooks} className="btn btn-secondary" style={{ marginTop: '1rem' }}>
            Retry
          </button>
        </div>
      )}

      {!isLoading && !error && books.length === 0 && (hasActiveFilters || showPreviouslyOwned) && (
        <div className="empty-state">
          <div className="empty-state-icon">🔍</div>
          {showPreviouslyOwned
            ? <p>No previously owned books.</p>
            : <><p>No books match your search or filters.</p><p>Try a different search, or clear the filters.</p></>
          }
        </div>
      )}

      {!isLoading && !error && books.length === 0 && !hasActiveFilters && !showPreviouslyOwned && (
        <div className="empty-state">
          <div className="empty-state-icon">📚</div>
          <h2 style={{ margin: '0 0 0.5rem' }}>
            {selectedLibrary ? `No books in ${selectedLibrary.name} yet` : 'Your library is empty'}
          </h2>
          {canEdit ? (
            <>
              <p>Add your first book. The quickest way is to scan the barcode on the back cover.</p>
              <div style={{ display: 'flex', gap: '0.75rem', justifyContent: 'center', flexWrap: 'wrap', marginTop: '1rem' }}>
                <button className="btn btn-primary" onClick={() => navigate('/add-book', { state: { openScanner: true } })}>
                  📷 Scan a barcode
                </button>
                <button className="btn btn-secondary" onClick={() => navigate('/add-book')}>
                  🔎 Search by title or ISBN
                </button>
                <button className="btn btn-secondary" onClick={() => navigate('/import')}>
                  📥 Import a spreadsheet
                </button>
              </div>
            </>
          ) : (
            <p>Books added by the owners of this household will show up here.</p>
          )}
        </div>
      )}

      {!isLoading && !error && books.length > 0 && displayedBooks.length === 0 && (
        <div className="empty-state">
          <div className="empty-state-icon">📚</div>
          {showPreviouslyOwned 
            ? <p>No previously owned books.</p>
            : searchQuery
              ? <><p>No books matching your search.</p><p>Try a different search term.</p></>
              : <><p>No books in your library yet.</p><p>Add your first book to get started!</p></>
          }
        </div>
      )}

      {!error && displayedBooks.length > 0 && (
        <>
          {viewMode === 'list' && isPhone && (
            <PhoneBookList
              books={displayedBooks}
              fields={displayFields.filter(f => f !== 'coverImage').slice(0, 2)}
              highlight={showPreviouslyOwned}
              onMoveLocation={canEdit
                ? (book, rect) => {
                    setMoveLibraryTarget(null)
                    setLocationSearch('')
                    setMoveLocationTarget(moveLocationTarget?.bookId === book.id ? null : { bookId: book.id, bookTitle: book.title, rect })
                  }
                : undefined}
              onMoveLibrary={canEdit && libraries.length > 1
                ? (book, rect) => {
                    setMoveLocationTarget(null)
                    setMoveLibraryTarget(moveLibraryTarget?.bookId === book.id ? null : { bookId: book.id, bookTitle: book.title, rect })
                  }
                : undefined}
              onOpen={(book) => {
                sessionStorage.setItem(SCROLL_BOOK_KEY, book.id)
                navigate(`/book/${book.id}`)
              }}
            />
          )}

          {viewMode === 'list' && !isPhone && (() => {
            const showCover = displayFields.includes('coverImage')
            const dataFields = displayFields.filter(f => f !== 'coverImage')
            // Build grid template: optional cover + title + each display field + action icons
            const hasMultipleLibraries = libraries.length > 1
            const otherHouseholds = households.filter(h => h.id !== selectedHousehold?.id)
            const hasMultipleHouseholds = otherHouseholds.length > 0
            const actionColCount = 2 + (hasMultipleLibraries ? 1 : 0) + (hasMultipleHouseholds ? 1 : 0) + 1  // catalog + move-loc + (move-lib?) + (move-hh?) + delete
            const dataColCount = (showCover ? 1 : 0) + 1 + dataFields.length
            const gridCols = `${showCover ? '50px ' : ''}minmax(200px, 2fr) ${dataFields.map(() => 'minmax(100px, 1fr)').join(' ')} ${Array(actionColCount).fill('28px').join(' ')}`
            const minWidth = dataColCount * 120 + actionColCount * 28
            
            // Helper to format a field value for display
            const formatValue = (value: any): string => {
              if (value === null || value === undefined || value === '') return '—'
              if (Array.isArray(value)) {
                if (value.length === 0) return '—'
                return value.map(v => typeof v === 'object' ? (v.text || v.name || JSON.stringify(v)) : v).join(', ')
              }
              if (typeof value === 'boolean') return value ? 'Yes' : 'No'
              if (typeof value === 'object') return JSON.stringify(value)
              return String(value)
            }

            return (
              <div style={{ overflowX: 'auto' }}>
                <div style={{
                  display: 'grid',
                  gridTemplateColumns: gridCols,
                  gap: '0',
                  minWidth: `${minWidth}px`,
                }}>
                  {/* Header row */}
                  <div style={{ display: 'contents' }}>
                    {showCover && <div style={{ padding: '0.5rem 0.75rem', fontSize: '0.7rem', fontWeight: 600, color: '#94a3b8', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '2px solid #e2e8f0', position: 'sticky', top: 0, backgroundColor: '#f8fafc', zIndex: 1 }} />}
                    <div style={{ padding: '0.5rem 0.75rem', fontSize: '0.7rem', fontWeight: 600, color: '#94a3b8', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '2px solid #e2e8f0', position: 'sticky', top: 0, backgroundColor: '#f8fafc', zIndex: 1 }}>Title</div>
                    {dataFields.map(fieldKey => {
                      const fieldDef = ALL_DISPLAY_FIELDS.find(f => f.key === fieldKey)
                      return (
                        <div key={fieldKey} style={{ padding: '0.5rem 0.75rem', fontSize: '0.7rem', fontWeight: 600, color: '#94a3b8', textTransform: 'uppercase', letterSpacing: '0.05em', borderBottom: '2px solid #e2e8f0', position: 'sticky', top: 0, backgroundColor: '#f8fafc', zIndex: 1 }}>
                          {fieldDef?.label || fieldKey}
                        </div>
                      )
                    })}
                    {Array.from({ length: actionColCount }).map((_, i) => (
                      <div key={`action-hdr-${i}`} style={{ padding: '0.5rem 0.1rem', borderBottom: '2px solid #e2e8f0', position: 'sticky', top: 0, backgroundColor: '#f8fafc', zIndex: 1 }} />
                    ))}
                  </div>

                  {/* Data rows */}
                  {displayedBooks.map((book) => (
                    <div
                      key={book.id}
                      className="library-list-row"
                      style={{ display: 'contents', cursor: 'pointer' }}
                      onClick={() => {
                        sessionStorage.setItem(SCROLL_BOOK_KEY, book.id)
                        navigate(`/book/${book.id}`)
                      }}
                    >
                      {/* Cover */}
                      {showCover && (
                      <div data-book-id={book.id} style={{ padding: '0.5rem 0.75rem', display: 'flex', alignItems: 'center', borderBottom: '1px solid #f1f5f9', backgroundColor: showPreviouslyOwned ? '#fffbeb' : 'white' }}>
                        {book.coverImageUrl ? (
                          <img
                            src={book.coverImageUrl}
                            alt={book.title}
                            data-fallbacks={JSON.stringify(book.coverImageFallbacks || [])}
                            data-fallback-index="0"
                            onError={(e) => {
                              const img = e.currentTarget
                              const fallbacks: string[] = JSON.parse(img.dataset.fallbacks || '[]')
                              const idx = parseInt(img.dataset.fallbackIndex || '0', 10)
                              if (idx < fallbacks.length) {
                                img.dataset.fallbackIndex = String(idx + 1)
                                img.src = fallbacks[idx]
                              } else {
                                const parent = img.parentElement
                                if (parent) {
                                  const placeholder = document.createElement('div')
                                  placeholder.style.cssText = 'width:40px;height:56px;border-radius:3px;background:#f1f5f9;border:1px solid #e2e8f0;display:flex;align-items:center;justify-content:center;color:#94a3b8;font-size:0.5rem;text-align:center;line-height:1.2'
                                  placeholder.textContent = 'No Cover'
                                  parent.replaceChild(placeholder, img)
                                }
                              }
                            }}
                            style={{ width: '40px', height: '56px', objectFit: 'cover', borderRadius: '3px' }}
                          />
                        ) : (
                          <div style={{
                            width: '40px', height: '56px', borderRadius: '3px',
                            backgroundColor: '#f1f5f9', border: '1px solid #e2e8f0',
                            display: 'flex', alignItems: 'center', justifyContent: 'center',
                            color: '#94a3b8', fontSize: '0.5rem', textAlign: 'center', lineHeight: 1.2,
                          }}>No Cover</div>
                        )}
                      </div>
                      )}

                      {/* Title + badges */}
                      <div style={{ padding: '0.5rem 0.75rem', display: 'flex', flexDirection: 'column', justifyContent: 'center', borderBottom: '1px solid #f1f5f9', backgroundColor: showPreviouslyOwned ? '#fffbeb' : 'white', minWidth: 0 }}>
                        <div style={{ display: 'flex', alignItems: 'center', gap: '0.4rem' }}>
                          <span style={{ fontSize: '0.875rem', fontWeight: 600, color: '#1e293b', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{book.title}</span>
                          {book.enrichedAt && (
                            <span title={`Enriched ${new Date(book.enrichedAt).toLocaleDateString()}`} style={{ flexShrink: 0, fontSize: '0.55rem', fontWeight: 700, padding: '1px 4px', borderRadius: '9999px', backgroundColor: '#dcfce7', color: '#16a34a' }}>✦</span>
                          )}
                          {book.inventoryVerifiedDate && (
                            <span title={`Verified ${new Date(book.inventoryVerifiedDate).toLocaleDateString()}`} style={{ flexShrink: 0, fontSize: '0.55rem', fontWeight: 700, padding: '1px 4px', borderRadius: '9999px', backgroundColor: '#dbeafe', color: '#2563eb' }}>✓</span>
                          )}
                        </div>
                        {book.subtitle && (
                          <div style={{ fontSize: '0.75rem', color: '#64748b', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{book.subtitle}</div>
                        )}
                      </div>

                      {/* Display fields — always render every column for alignment */}
                      {dataFields.map(fieldKey => (
                        <div
                          key={fieldKey}
                          style={{
                            padding: '0.5rem 0.75rem',
                            display: 'flex',
                            alignItems: 'center',
                            borderBottom: '1px solid #f1f5f9',
                            backgroundColor: showPreviouslyOwned ? '#fffbeb' : 'white',
                            minWidth: 0,
                          }}
                        >
                          <span style={{ fontSize: '0.8rem', color: '#475569', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>
                            {formatValue((book as any)[fieldKey])}
                          </span>
                        </div>
                      ))}

                      {/* Catalog card icon */}
                      <div style={{ padding: '0.35rem 0', display: 'flex', alignItems: 'center', justifyContent: 'center', borderBottom: '1px solid #f1f5f9', backgroundColor: showPreviouslyOwned ? '#fffbeb' : 'white' }}>
                        <button
                          onClick={(e) => {
                            e.stopPropagation()
                            if (catalogPopover?.bookId === book.id) { setCatalogPopover(null) }
                            else { setCatalogPopover({ bookId: book.id, rect: e.currentTarget.getBoundingClientRect() }) }
                          }}
                          onMouseEnter={(e) => {
                            e.stopPropagation()
                            if (catalogTimeoutRef.current) clearTimeout(catalogTimeoutRef.current)
                            setCatalogPopover({ bookId: book.id, rect: e.currentTarget.getBoundingClientRect() })
                          }}
                          onMouseLeave={() => {
                            catalogTimeoutRef.current = setTimeout(() => setCatalogPopover(null), 300)
                          }}
                          title="View catalog card"
                          style={{
                            width: '24px', height: '24px', borderRadius: '4px',
                            border: 'none', background: 'transparent', cursor: 'pointer',
                            display: 'flex', alignItems: 'center', justifyContent: 'center',
                            fontSize: '0.7rem', opacity: catalogPopover?.bookId === book.id ? 1 : 0.35, transition: 'opacity 0.15s',
                          }}
                        >
                          📇
                        </button>
                      </div>

                      {/* Move to location icon */}
                      <div style={{ padding: '0.35rem 0', display: 'flex', alignItems: 'center', justifyContent: 'center', borderBottom: '1px solid #f1f5f9', backgroundColor: showPreviouslyOwned ? '#fffbeb' : 'white' }}>
                        {canEdit && <button
                          onClick={(e) => {
                            e.stopPropagation()
                            if (moveLocationTarget?.bookId === book.id) {
                              setMoveLocationTarget(null)
                              setLocationSearch('')
                            } else {
                              setMoveLocationTarget({ bookId: book.id, bookTitle: book.title, rect: e.currentTarget.getBoundingClientRect() })
                              setLocationSearch('')
                            }
                          }}
                          title="Move to location"
                          style={{
                            width: '24px', height: '24px', borderRadius: '4px',
                            border: 'none', background: 'transparent', cursor: 'pointer',
                            display: 'flex', alignItems: 'center', justifyContent: 'center',
                            fontSize: '0.7rem', opacity: moveLocationTarget?.bookId === book.id ? 1 : 0.3, transition: 'opacity 0.15s',
                          }}
                          onMouseEnter={e => (e.currentTarget.style.opacity = '1')}
                          onMouseLeave={e => { if (moveLocationTarget?.bookId !== book.id) e.currentTarget.style.opacity = '0.3' }}
                        >
                          📍
                        </button>}
                      </div>

                      {/* Move to library icon */}
                      {libraries.length > 1 && (
                        <div style={{ padding: '0.35rem 0', display: 'flex', alignItems: 'center', justifyContent: 'center', borderBottom: '1px solid #f1f5f9', backgroundColor: showPreviouslyOwned ? '#fffbeb' : 'white' }}>
                          {canEdit && <button
                            onClick={(e) => {
                              e.stopPropagation()
                              if (moveLibraryTarget?.bookId === book.id) {
                                setMoveLibraryTarget(null)
                              } else {
                                setMoveLibraryTarget({ bookId: book.id, bookTitle: book.title, rect: e.currentTarget.getBoundingClientRect() })
                              }
                            }}
                            title="Move to library"
                            style={{
                              width: '24px', height: '24px', borderRadius: '4px',
                              border: 'none', background: 'transparent', cursor: 'pointer',
                              display: 'flex', alignItems: 'center', justifyContent: 'center',
                              fontSize: '0.7rem', opacity: moveLibraryTarget?.bookId === book.id ? 1 : 0.3, transition: 'opacity 0.15s',
                            }}
                            onMouseEnter={e => (e.currentTarget.style.opacity = '1')}
                            onMouseLeave={e => { if (moveLibraryTarget?.bookId !== book.id) e.currentTarget.style.opacity = '0.3' }}
                          >
                            📚
                          </button>}
                        </div>
                      )}

                      {/* Move to household icon */}
                      {households.filter(h => h.id !== selectedHousehold?.id).length > 0 && (
                        <div style={{ padding: '0.35rem 0', display: 'flex', alignItems: 'center', justifyContent: 'center', borderBottom: '1px solid #f1f5f9', backgroundColor: showPreviouslyOwned ? '#fffbeb' : 'white' }}>
                          {canEdit && <button
                            onClick={(e) => {
                              e.stopPropagation()
                              if (moveHouseholdTarget?.bookId === book.id) {
                                setMoveHouseholdTarget(null)
                              } else {
                                setMoveHouseholdTarget({ bookId: book.id, bookTitle: book.title, rect: e.currentTarget.getBoundingClientRect() })
                              }
                            }}
                            title="Move to household"
                            disabled={isMovingHousehold}
                            style={{
                              width: '24px', height: '24px', borderRadius: '4px',
                              border: 'none', background: 'transparent', cursor: isMovingHousehold ? 'wait' : 'pointer',
                              display: 'flex', alignItems: 'center', justifyContent: 'center',
                              fontSize: '0.7rem', opacity: moveHouseholdTarget?.bookId === book.id ? 1 : 0.3, transition: 'opacity 0.15s',
                            }}
                            onMouseEnter={e => (e.currentTarget.style.opacity = '1')}
                            onMouseLeave={e => { if (moveHouseholdTarget?.bookId !== book.id) e.currentTarget.style.opacity = '0.3' }}
                          >
                            📦
                          </button>}
                        </div>
                      )}

                      {/* Delete button */}
                      <div style={{ padding: '0.35rem 0', display: 'flex', alignItems: 'center', justifyContent: 'center', borderBottom: '1px solid #f1f5f9', backgroundColor: showPreviouslyOwned ? '#fffbeb' : 'white' }}>
                        {canEdit && <button
                          onClick={(e) => { e.stopPropagation(); setDeleteTarget({ id: book.id, title: book.title }) }}
                          title="Remove book"
                          style={{
                            width: '24px', height: '24px', borderRadius: '4px',
                            border: 'none', background: 'transparent', cursor: 'pointer',
                            display: 'flex', alignItems: 'center', justifyContent: 'center',
                            fontSize: '0.7rem', opacity: 0.3, transition: 'opacity 0.15s',
                          }}
                          onMouseEnter={e => (e.currentTarget.style.opacity = '1')}
                          onMouseLeave={e => (e.currentTarget.style.opacity = '0.3')}
                        >
                          🗑️
                        </button>}
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            )
          })()}

          {viewMode === 'grid' && (
            <div className="book-grid">
              {displayedBooks.map((book) => (
                <div key={book.id} style={{ cursor: 'pointer', position: 'relative' }} data-book-id={book.id}>
                  <div onClick={() => {
                    sessionStorage.setItem(SCROLL_BOOK_KEY, book.id)
                    navigate(`/book/${book.id}`)
                  }}>
                    <BookCard book={book} displayFields={displayFields} />
                  </div>
                  {/* Catalog card icon overlay */}
                  <div style={{ position: 'absolute', top: '6px', right: '6px', zIndex: 10 }}>
                    <button
                      onClick={(e) => {
                        e.stopPropagation()
                        if (catalogPopover?.bookId === book.id) { setCatalogPopover(null) }
                        else { setCatalogPopover({ bookId: book.id, rect: e.currentTarget.getBoundingClientRect() }) }
                      }}
                      onMouseEnter={(e) => {
                        e.stopPropagation()
                        if (catalogTimeoutRef.current) clearTimeout(catalogTimeoutRef.current)
                        setCatalogPopover({ bookId: book.id, rect: e.currentTarget.getBoundingClientRect() })
                      }}
                      onMouseLeave={() => {
                        catalogTimeoutRef.current = setTimeout(() => setCatalogPopover(null), 300)
                      }}
                      title="View catalog card"
                      style={{
                        width: '28px', height: '28px', borderRadius: '6px',
                        border: 'none', background: catalogPopover?.bookId === book.id ? 'rgba(255,255,255,0.95)' : 'rgba(255,255,255,0.7)',
                        cursor: 'pointer', display: 'flex', alignItems: 'center', justifyContent: 'center',
                        fontSize: '0.8rem', opacity: catalogPopover?.bookId === book.id ? 1 : 0.5,
                        transition: 'opacity 0.15s, background 0.15s',
                        boxShadow: '0 1px 3px rgba(0,0,0,0.15)',
                      }}
                    >
                      📇
                    </button>
                  </div>
                </div>
              ))}
            </div>
          )}
        </>
      )}

      {/* Move-to-Location dropdown (portal to avoid overflow clipping) */}
      {moveLocationTarget && !showNewLocationModal && createPortal((() => {
        const r = moveLocationTarget.rect
        const dropW = 260
        const dropH = 340
        // Position below the button, right-aligned
        let left = r.right - dropW
        if (left < 8) left = 8
        if (left + dropW > window.innerWidth - 8) left = window.innerWidth - dropW - 8
        let top = r.bottom + 4
        // If not enough room below, show above
        if (top + dropH > window.innerHeight - 8) top = r.top - dropH - 4
        if (top < 8) top = 8
        const targetBook = displayedBooks.find(b => b.id === moveLocationTarget.bookId)
        const currentLocId = targetBook ? (targetBook as any).locationId : null
        const filtered = locations.filter(l =>
          l.name.toLowerCase().includes(locationSearch.toLowerCase())
        )
        return (
          <div
            ref={moveLocationRef}
            onClick={(e) => e.stopPropagation()}
            style={{
              position: 'fixed', left, top, zIndex: 9999, width: dropW,
              backgroundColor: 'white', borderRadius: '8px',
              boxShadow: '0 4px 20px rgba(0,0,0,0.18)', border: '1px solid #e2e8f0',
              maxHeight: `${dropH}px`, display: 'flex', flexDirection: 'column',
              overflow: 'hidden',
            }}
          >
            {/* Search / filter input */}
            <div style={{ padding: '0.5rem', borderBottom: '1px solid #f1f5f9' }}>
              <input
                ref={locationSearchRef}
                type="text"
                placeholder="Filter locations..."
                value={locationSearch}
                onChange={e => setLocationSearch(e.target.value)}
                style={{
                  width: '100%', padding: '0.4rem 0.6rem', border: '1px solid #d1d5db',
                  borderRadius: '6px', fontSize: '0.85rem', outline: 'none',
                }}
                onFocus={e => (e.currentTarget.style.borderColor = '#93c5fd')}
                onBlur={e => (e.currentTarget.style.borderColor = '#d1d5db')}
              />
            </div>
            {/* Header */}
            <div style={{
              padding: '0.35rem 0.75rem', fontSize: '0.7rem', fontWeight: 600,
              color: '#94a3b8', textTransform: 'uppercase', letterSpacing: '0.05em',
              borderBottom: '1px solid #f1f5f9',
            }}>
              Move to location
            </div>
            {/* Location list */}
            <div style={{ overflowY: 'auto', flex: 1 }}>
              {/* No location / clear */}
              <button
                onClick={() => handleMoveToLocation(moveLocationTarget.bookId, '')}
                style={{
                  display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                  padding: '0.5rem 0.75rem', border: 'none',
                  background: !currentLocId ? '#f0fdf4' : 'none',
                  cursor: 'pointer', fontSize: '0.875rem', textAlign: 'left',
                  color: !currentLocId ? '#16a34a' : '#64748b', fontStyle: 'italic',
                }}
                onMouseEnter={e => (e.currentTarget.style.backgroundColor = '#f1f5f9')}
                onMouseLeave={e => (e.currentTarget.style.backgroundColor = !currentLocId ? '#f0fdf4' : 'transparent')}
              >
                ✕ No location
              </button>
              {filtered.map(loc => (
                <button
                  key={loc.id}
                  onClick={() => handleMoveToLocation(moveLocationTarget.bookId, loc.id)}
                  style={{
                    display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                    padding: '0.5rem 0.75rem', border: 'none',
                    background: currentLocId === loc.id ? '#f0fdf4' : 'none',
                    cursor: 'pointer', fontSize: '0.875rem', textAlign: 'left',
                    color: currentLocId === loc.id ? '#16a34a' : '#1e293b',
                    fontWeight: currentLocId === loc.id ? 600 : 400,
                  }}
                  onMouseEnter={e => (e.currentTarget.style.backgroundColor = '#f1f5f9')}
                  onMouseLeave={e => (e.currentTarget.style.backgroundColor = currentLocId === loc.id ? '#f0fdf4' : 'transparent')}
                >
                  📍 {loc.name}
                  {currentLocId === loc.id && <span style={{ marginLeft: 'auto', fontSize: '0.75rem', color: '#16a34a' }}>✓</span>}
                </button>
              ))}
              {filtered.length === 0 && locationSearch && (
                <div style={{ padding: '0.75rem', color: '#94a3b8', fontSize: '0.85rem', textAlign: 'center' }}>
                  No matching locations
                </div>
              )}
            </div>
            {/* Add new location */}
            <div style={{ borderTop: '1px solid #e2e8f0', flexShrink: 0 }}>
              <button
                onClick={() => {
                  setNewLocName(locationSearch)
                  setShowNewLocationModal(true)
                }}
                style={{
                  display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                  padding: '0.6rem 0.75rem', border: 'none', background: 'none',
                  cursor: 'pointer', fontSize: '0.875rem', textAlign: 'left',
                  color: '#2563eb', fontWeight: 500,
                }}
                onMouseEnter={e => (e.currentTarget.style.backgroundColor = '#eff6ff')}
                onMouseLeave={e => (e.currentTarget.style.backgroundColor = 'transparent')}
              >
                ＋ Add new location{locationSearch ? `: "${locationSearch}"` : ''}
              </button>
            </div>
          </div>
        )
      })(), document.body)}

      {/* Move-to-Library dropdown (portal) */}
      {moveLibraryTarget && createPortal((() => {
        const r = moveLibraryTarget.rect
        const dropW = 260
        const dropH = 280
        let left = r.right - dropW
        if (left < 8) left = 8
        if (left + dropW > window.innerWidth - 8) left = window.innerWidth - dropW - 8
        let top = r.bottom + 4
        if (top + dropH > window.innerHeight - 8) top = r.top - dropH - 4
        if (top < 8) top = 8
        const targetBook = displayedBooks.find(b => b.id === moveLibraryTarget.bookId)
        const currentLibId = targetBook ? (targetBook as any).libraryId : null
        return (
          <div
            ref={moveLibraryRef}
            onClick={(e) => e.stopPropagation()}
            style={{
              position: 'fixed', left, top, zIndex: 9999, width: dropW,
              backgroundColor: 'white', borderRadius: '8px',
              boxShadow: '0 4px 20px rgba(0,0,0,0.18)', border: '1px solid #e2e8f0',
              maxHeight: `${dropH}px`, display: 'flex', flexDirection: 'column',
              overflow: 'hidden',
            }}
          >
            <div style={{
              padding: '0.35rem 0.75rem', fontSize: '0.7rem', fontWeight: 600,
              color: '#94a3b8', textTransform: 'uppercase', letterSpacing: '0.05em',
              borderBottom: '1px solid #f1f5f9',
            }}>
              Move to library
            </div>
            <div style={{ overflowY: 'auto', flex: 1 }}>
              {libraries.map(lib => (
                <button
                  key={lib.id}
                  onClick={() => handleMoveToLibrary(moveLibraryTarget.bookId, lib.id)}
                  style={{
                    display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                    padding: '0.5rem 0.75rem', border: 'none',
                    background: currentLibId === lib.id ? '#f0fdf4' : 'none',
                    cursor: currentLibId === lib.id ? 'default' : 'pointer',
                    fontSize: '0.875rem', textAlign: 'left',
                    color: currentLibId === lib.id ? '#16a34a' : '#1e293b',
                    fontWeight: currentLibId === lib.id ? 600 : 400,
                  }}
                  disabled={currentLibId === lib.id}
                  onMouseEnter={e => { if (currentLibId !== lib.id) e.currentTarget.style.backgroundColor = '#f1f5f9' }}
                  onMouseLeave={e => (e.currentTarget.style.backgroundColor = currentLibId === lib.id ? '#f0fdf4' : 'transparent')}
                >
                  📖 {lib.name}
                  {currentLibId === lib.id && <span style={{ marginLeft: 'auto', fontSize: '0.75rem', color: '#16a34a' }}>✓</span>}
                </button>
              ))}
            </div>
          </div>
        )
      })(), document.body)}

      {/* Move-to-Household dropdown (portal) */}
      {moveHouseholdTarget && createPortal((() => {
        const r = moveHouseholdTarget.rect
        const dropW = 260
        const dropH = 280
        let left = r.right - dropW
        if (left < 8) left = 8
        if (left + dropW > window.innerWidth - 8) left = window.innerWidth - dropW - 8
        let top = r.bottom + 4
        if (top + dropH > window.innerHeight - 8) top = r.top - dropH - 4
        if (top < 8) top = 8
        const otherHh = households.filter(h => h.id !== selectedHousehold?.id)
        return (
          <div
            ref={moveHouseholdRef}
            onClick={(e) => e.stopPropagation()}
            style={{
              position: 'fixed', left, top, zIndex: 9999, width: dropW,
              backgroundColor: 'white', borderRadius: '8px',
              boxShadow: '0 4px 20px rgba(0,0,0,0.18)', border: '1px solid #e2e8f0',
              maxHeight: `${dropH}px`, display: 'flex', flexDirection: 'column',
              overflow: 'hidden',
            }}
          >
            <div style={{
              padding: '0.35rem 0.75rem', fontSize: '0.7rem', fontWeight: 600,
              color: '#94a3b8', textTransform: 'uppercase', letterSpacing: '0.05em',
              borderBottom: '1px solid #f1f5f9',
            }}>
              Move to household
            </div>
            <div style={{ padding: '0.4rem 0.75rem', fontSize: '0.75rem', color: '#ef4444', borderBottom: '1px solid #f1f5f9' }}>
              ⚠️ This will remove the book from this household
            </div>
            <div style={{ overflowY: 'auto', flex: 1 }}>
              {otherHh.map(h => (
                <button
                  key={h.id}
                  onClick={() => handleMoveToHousehold(moveHouseholdTarget.bookId, h.id, h.name)}
                  disabled={isMovingHousehold}
                  style={{
                    display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                    padding: '0.5rem 0.75rem', border: 'none', background: 'none',
                    cursor: isMovingHousehold ? 'wait' : 'pointer',
                    fontSize: '0.875rem', textAlign: 'left', color: '#1e293b',
                    opacity: isMovingHousehold ? 0.6 : 1,
                  }}
                  onMouseEnter={e => (e.currentTarget.style.backgroundColor = '#f1f5f9')}
                  onMouseLeave={e => (e.currentTarget.style.backgroundColor = 'transparent')}
                >
                  🏠 {h.name}
                </button>
              ))}
            </div>
          </div>
        )
      })(), document.body)}

      {/* Catalog Card Popover (portal to avoid overflow clipping) */}
      {catalogPopover && catalogPopoverBook && createPortal((() => {
        const r = catalogPopover.rect
        const cardW = 500
        const cardH = 340
        // Try to position to the left of the button; if not enough room, go right
        let left = r.left - cardW - 12
        if (left < 8) left = r.right + 12
        // Vertically center on the button, but clamp to viewport
        let top = r.top + r.height / 2 - cardH / 2
        if (top < 8) top = 8
        if (top + cardH > window.innerHeight - 8) top = window.innerHeight - cardH - 8
        return (
          <div
            onMouseEnter={() => { if (catalogTimeoutRef.current) clearTimeout(catalogTimeoutRef.current) }}
            onMouseLeave={() => { catalogTimeoutRef.current = setTimeout(() => setCatalogPopover(null), 300) }}
            onClick={(e) => e.stopPropagation()}
            style={{
              position: 'fixed',
              left,
              top,
              zIndex: 999,
              filter: 'drop-shadow(0 8px 24px rgba(0,0,0,0.25))',
            }}
          >
            <CardCatalogView book={catalogPopoverBook} displayFields={displayFields} />
          </div>
        )
      })(), document.body)}

      {/* Delete Confirmation Modal */}
      {deleteTarget && (
        <div style={{
          position: 'fixed', inset: 0, backgroundColor: 'rgba(0,0,0,0.5)',
          display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1000,
        }} onClick={() => setDeleteTarget(null)}>
          <div style={{
            backgroundColor: 'white', borderRadius: '12px', padding: '2rem',
            maxWidth: '480px', width: '90%', boxShadow: '0 20px 60px rgba(0,0,0,0.3)',
          }} onClick={e => e.stopPropagation()}>
            <h3 style={{ fontSize: '1.25rem', fontWeight: 700, marginBottom: '0.5rem' }}>
              Remove "{deleteTarget.title}"?
            </h3>
            <p style={{ color: '#64748b', fontSize: '0.9rem', marginBottom: '1.5rem', lineHeight: 1.6 }}>
              Choose how you'd like to handle this book:
            </p>

            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.75rem' }}>
              <button
                onClick={() => handleSoftDelete(deleteTarget.id)}
                disabled={isDeleting}
                style={{
                  padding: '1rem', borderRadius: '8px', border: '2px solid #f59e0b',
                  backgroundColor: '#fffbeb', cursor: 'pointer', textAlign: 'left',
                  opacity: isDeleting ? 0.6 : 1,
                }}
              >
                <div style={{ fontWeight: 600, color: '#92400e', marginBottom: '0.25rem' }}>
                  📦 Mark as Previously Owned
                </div>
                <div style={{ fontSize: '0.8rem', color: '#a16207' }}>
                  Keep the record but mark it as no longer in your collection.
                </div>
              </button>

              <button
                onClick={() => handleHardDelete(deleteTarget.id)}
                disabled={isDeleting}
                style={{
                  padding: '1rem', borderRadius: '8px', border: '2px solid #ef4444',
                  backgroundColor: '#fef2f2', cursor: 'pointer', textAlign: 'left',
                  opacity: isDeleting ? 0.6 : 1,
                }}
              >
                <div style={{ fontWeight: 600, color: '#dc2626', marginBottom: '0.25rem' }}>
                  🗑️ Permanently Delete
                </div>
                <div style={{ fontSize: '0.8rem', color: '#b91c1c' }}>
                  Remove the book completely. This cannot be undone.
                </div>
              </button>

              <button
                onClick={() => setDeleteTarget(null)}
                style={{
                  padding: '0.75rem', borderRadius: '8px', border: '1px solid #e2e8f0',
                  backgroundColor: '#f8fafc', cursor: 'pointer', fontWeight: 600, color: '#64748b',
                }}
              >
                Cancel
              </button>
            </div>
          </div>
        </div>
      )}

      {/* New Location Modal */}
      {showNewLocationModal && moveLocationTarget && (
        <div
          style={{
            position: 'fixed', inset: 0, backgroundColor: 'rgba(0,0,0,0.4)',
            display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1100,
          }}
          onClick={() => { setShowNewLocationModal(false); setNewLocName(''); setNewLocDescription(''); setNewLocType('shelf') }}
        >
          <div
            style={{
              backgroundColor: 'white', borderRadius: '12px', padding: '2rem',
              maxWidth: '480px', width: '90%', boxShadow: '0 20px 60px rgba(0,0,0,0.3)',
            }}
            onClick={e => e.stopPropagation()}
          >
            <h3 style={{ fontSize: '1.25rem', fontWeight: 700, marginBottom: '1.25rem', color: '#1e293b' }}>
              New Physical Location
            </h3>

            <div style={{ marginBottom: '1rem' }}>
              <label style={{ display: 'block', fontWeight: 500, fontSize: '0.875rem', color: '#374151', marginBottom: '0.35rem' }}>
                Location Name *
              </label>
              <input
                type="text"
                value={newLocName}
                onChange={e => setNewLocName(e.target.value)}
                placeholder="e.g. Living Room Bookshelf, Top Shelf"
                autoFocus
                style={{
                  width: '100%', padding: '0.6rem 0.75rem', border: '1px solid #d1d5db',
                  borderRadius: '6px', fontSize: '0.95rem', outline: 'none',
                }}
                onKeyDown={e => { if (e.key === 'Enter' && newLocName.trim()) handleCreateAndMoveToLocation(moveLocationTarget.bookId) }}
              />
            </div>

            <div style={{ marginBottom: '1rem' }}>
              <label style={{ display: 'block', fontWeight: 500, fontSize: '0.875rem', color: '#374151', marginBottom: '0.35rem' }}>
                Type
              </label>
              <select
                value={newLocType}
                onChange={e => setNewLocType(e.target.value)}
                style={{
                  width: '100%', padding: '0.6rem 0.75rem', border: '1px solid #d1d5db',
                  borderRadius: '6px', fontSize: '0.95rem', background: 'white', cursor: 'pointer',
                }}
              >
                <option value="room">🏠 Room</option>
                <option value="shelf">📚 Shelf / Bookcase</option>
                <option value="cabinet">🗄️ Cabinet / Closet</option>
                <option value="box">📦 Box / Container</option>
                <option value="other">📍 Other</option>
              </select>
            </div>

            <div style={{ marginBottom: '1rem' }}>
              <label style={{ display: 'block', fontWeight: 500, fontSize: '0.875rem', color: '#374151', marginBottom: '0.35rem' }}>
                Description
              </label>
              <textarea
                value={newLocDescription}
                onChange={e => setNewLocDescription(e.target.value)}
                placeholder="Any notes about this location..."
                style={{
                  width: '100%', padding: '0.6rem 0.75rem', border: '1px solid #d1d5db',
                  borderRadius: '6px', fontSize: '0.95rem', outline: 'none',
                  resize: 'vertical', minHeight: '60px',
                }}
              />
            </div>

            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.75rem', marginTop: '1.5rem' }}>
              <button
                onClick={() => { setShowNewLocationModal(false); setNewLocName(''); setNewLocDescription(''); setNewLocType('shelf') }}
                style={{
                  padding: '0.6rem 1.25rem', borderRadius: '8px', border: '1px solid #e2e8f0',
                  backgroundColor: '#f8fafc', cursor: 'pointer', fontWeight: 600, color: '#64748b',
                }}
              >
                Cancel
              </button>
              <button
                disabled={!newLocName.trim() || isCreatingLocation}
                onClick={() => handleCreateAndMoveToLocation(moveLocationTarget.bookId)}
                style={{
                  padding: '0.6rem 1.25rem', borderRadius: '8px', border: 'none',
                  backgroundColor: !newLocName.trim() ? '#cbd5e1' : '#3b82f6',
                  color: 'white', fontWeight: 600, cursor: !newLocName.trim() ? 'default' : 'pointer',
                  opacity: isCreatingLocation ? 0.7 : 1,
                }}
              >
                {isCreatingLocation ? '⏳ Creating...' : 'Add & Move Here'}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* ── Batch Delete Confirmation Modal ── */}
      {batchAction === 'delete' && (
        <div style={{
          position: 'fixed', inset: 0, backgroundColor: 'rgba(0,0,0,0.5)',
          display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1200,
        }} onClick={() => { if (!isBatchProcessing) { setBatchAction(null); setBatchConfirmText('') } }}>
          <div style={{
            backgroundColor: 'white', borderRadius: '12px', padding: '2rem',
            maxWidth: '520px', width: '90%', boxShadow: '0 20px 60px rgba(0,0,0,0.3)',
          }} onClick={e => e.stopPropagation()}>
            {!isBatchProcessing ? (
              <>
                <h3 style={{ fontSize: '1.25rem', fontWeight: 700, marginBottom: '0.5rem', color: '#dc2626' }}>
                  ⚠️ Batch Delete — {displayedBooks.length} Book{displayedBooks.length !== 1 ? 's' : ''}
                </h3>
                <p style={{ color: '#64748b', fontSize: '0.9rem', marginBottom: '1rem', lineHeight: 1.6 }}>
                  This will affect <strong>all {displayedBooks.length} books</strong> matching your current filters.
                  Please choose an action below.
                </p>

                <div style={{
                  backgroundColor: '#fef2f2', border: '1px solid #fca5a5', borderRadius: '8px',
                  padding: '0.75rem 1rem', marginBottom: '1.25rem',
                }}>
                  <p style={{ fontSize: '0.85rem', color: '#991b1b', fontWeight: 600, margin: 0, marginBottom: '0.5rem' }}>
                    To confirm, type the number <strong>{displayedBooks.length}</strong> below:
                  </p>
                  <input
                    type="text"
                    value={batchConfirmText}
                    onChange={e => setBatchConfirmText(e.target.value)}
                    placeholder={`Type ${displayedBooks.length} to confirm`}
                    autoFocus
                    style={{
                      width: '100%', padding: '0.5rem 0.75rem', border: '2px solid #fca5a5',
                      borderRadius: '6px', fontSize: '1rem', outline: 'none', textAlign: 'center',
                      fontWeight: 700,
                    }}
                    onFocus={e => (e.currentTarget.style.borderColor = '#ef4444')}
                    onBlur={e => (e.currentTarget.style.borderColor = '#fca5a5')}
                  />
                </div>

                <div style={{ display: 'flex', flexDirection: 'column', gap: '0.75rem' }}>
                  <button
                    onClick={() => handleBatchSoftDelete(displayedBooks.map(b => b.id))}
                    disabled={batchConfirmText !== String(displayedBooks.length)}
                    style={{
                      padding: '1rem', borderRadius: '8px', border: '2px solid #f59e0b',
                      backgroundColor: '#fffbeb', cursor: batchConfirmText === String(displayedBooks.length) ? 'pointer' : 'not-allowed',
                      textAlign: 'left',
                      opacity: batchConfirmText === String(displayedBooks.length) ? 1 : 0.5,
                    }}
                  >
                    <div style={{ fontWeight: 600, color: '#92400e', marginBottom: '0.25rem' }}>
                      📦 Mark All as Previously Owned
                    </div>
                    <div style={{ fontSize: '0.8rem', color: '#a16207' }}>
                      Keep the records but mark them as no longer in your collection.
                    </div>
                  </button>

                  <button
                    onClick={() => handleBatchHardDelete(displayedBooks.map(b => b.id))}
                    disabled={batchConfirmText !== String(displayedBooks.length)}
                    style={{
                      padding: '1rem', borderRadius: '8px', border: '2px solid #ef4444',
                      backgroundColor: '#fef2f2', cursor: batchConfirmText === String(displayedBooks.length) ? 'pointer' : 'not-allowed',
                      textAlign: 'left',
                      opacity: batchConfirmText === String(displayedBooks.length) ? 1 : 0.5,
                    }}
                  >
                    <div style={{ fontWeight: 600, color: '#dc2626', marginBottom: '0.25rem' }}>
                      🗑️ Permanently Delete All
                    </div>
                    <div style={{ fontSize: '0.8rem', color: '#b91c1c' }}>
                      Remove all {displayedBooks.length} books completely. This cannot be undone.
                    </div>
                  </button>

                  <button
                    onClick={() => { setBatchAction(null); setBatchConfirmText('') }}
                    style={{
                      padding: '0.75rem', borderRadius: '8px', border: '1px solid #e2e8f0',
                      backgroundColor: '#f8fafc', cursor: 'pointer', fontWeight: 600, color: '#64748b',
                    }}
                  >
                    Cancel
                  </button>
                </div>
              </>
            ) : (
              <div style={{ textAlign: 'center', padding: '1rem 0' }}>
                <div style={{ fontSize: '1.5rem', marginBottom: '1rem' }}>⏳</div>
                <h3 style={{ fontSize: '1.1rem', fontWeight: 600, marginBottom: '0.75rem' }}>
                  Processing...
                </h3>
                {batchProgress && (
                  <>
                    <div style={{
                      width: '100%', height: '8px', backgroundColor: '#e2e8f0',
                      borderRadius: '4px', overflow: 'hidden', marginBottom: '0.5rem',
                    }}>
                      <div style={{
                        height: '100%', backgroundColor: '#3b82f6', borderRadius: '4px',
                        width: `${(batchProgress.done / batchProgress.total) * 100}%`,
                        transition: 'width 0.2s',
                      }} />
                    </div>
                    <p style={{ fontSize: '0.85rem', color: '#64748b', margin: '0.25rem 0' }}>
                      {batchProgress.done} of {batchProgress.total} books processed — {Math.round((batchProgress.done / batchProgress.total) * 100)}%
                    </p>
                    {batchProgress.done > 0 && (() => {
                      const elapsed = (Date.now() - batchProgress.startedAt) / 1000
                      const perItem = elapsed / batchProgress.done
                      const remaining = Math.ceil(perItem * (batchProgress.total - batchProgress.done))
                      const mins = Math.floor(remaining / 60)
                      const secs = remaining % 60
                      return <p style={{ fontSize: '0.8rem', color: '#94a3b8', margin: 0 }}>~{mins > 0 ? `${mins}m ` : ''}{secs}s remaining</p>
                    })()}
                  </>
                )}
              </div>
            )}
          </div>
        </div>
      )}

      {/* ── Batch Move to Location Modal ── */}
      {batchAction === 'move-location' && (
        <div style={{
          position: 'fixed', inset: 0, backgroundColor: 'rgba(0,0,0,0.5)',
          display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1200,
        }} onClick={() => { if (!isBatchProcessing) { setBatchAction(null); setBatchLocationSearch('') } }}>
          <div style={{
            backgroundColor: 'white', borderRadius: '12px', padding: '2rem',
            maxWidth: '480px', width: '90%', boxShadow: '0 20px 60px rgba(0,0,0,0.3)',
          }} onClick={e => e.stopPropagation()}>
            {!isBatchProcessing ? (
              <>
                <h3 style={{ fontSize: '1.15rem', fontWeight: 700, marginBottom: '0.25rem' }}>
                  📍 Move {displayedBooks.length} Book{displayedBooks.length !== 1 ? 's' : ''} to Location
                </h3>
                <p style={{ color: '#64748b', fontSize: '0.85rem', marginBottom: '1rem' }}>
                  Choose a location for all books matching current filters.
                </p>

                <input
                  type="text"
                  placeholder="Filter locations..."
                  value={batchLocationSearch}
                  onChange={e => setBatchLocationSearch(e.target.value)}
                  autoFocus
                  style={{
                    width: '100%', padding: '0.5rem 0.75rem', border: '1px solid #d1d5db',
                    borderRadius: '6px', fontSize: '0.9rem', outline: 'none', marginBottom: '0.75rem',
                    boxSizing: 'border-box',
                  }}
                />

                <div style={{ maxHeight: '280px', overflowY: 'auto', marginBottom: '1rem' }}>
                  <button
                    onClick={() => handleBatchMoveToLocation(displayedBooks.map(b => b.id), '')}
                    style={{
                      display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                      padding: '0.6rem 0.75rem', border: 'none', background: 'none',
                      cursor: 'pointer', fontSize: '0.875rem', textAlign: 'left',
                      color: '#64748b', fontStyle: 'italic', borderRadius: '6px',
                    }}
                    onMouseEnter={e => (e.currentTarget.style.backgroundColor = '#f1f5f9')}
                    onMouseLeave={e => (e.currentTarget.style.backgroundColor = 'transparent')}
                  >
                    ✕ Clear location (no location)
                  </button>
                  {locations
                    .filter(l => l.name.toLowerCase().includes(batchLocationSearch.toLowerCase()))
                    .map(loc => (
                      <button
                        key={loc.id}
                        onClick={() => handleBatchMoveToLocation(displayedBooks.map(b => b.id), loc.id)}
                        style={{
                          display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                          padding: '0.6rem 0.75rem', border: 'none', background: 'none',
                          cursor: 'pointer', fontSize: '0.875rem', textAlign: 'left',
                          color: '#1e293b', borderRadius: '6px',
                        }}
                        onMouseEnter={e => (e.currentTarget.style.backgroundColor = '#f1f5f9')}
                        onMouseLeave={e => (e.currentTarget.style.backgroundColor = 'transparent')}
                      >
                        📍 {loc.name}
                      </button>
                    ))}
                  {locations.filter(l => l.name.toLowerCase().includes(batchLocationSearch.toLowerCase())).length === 0 && batchLocationSearch && (
                    <div style={{ padding: '0.75rem', color: '#94a3b8', fontSize: '0.85rem', textAlign: 'center' }}>
                      No matching locations
                    </div>
                  )}
                </div>

                <button
                  onClick={() => { setBatchAction(null); setBatchLocationSearch('') }}
                  style={{
                    width: '100%', padding: '0.75rem', borderRadius: '8px', border: '1px solid #e2e8f0',
                    backgroundColor: '#f8fafc', cursor: 'pointer', fontWeight: 600, color: '#64748b',
                  }}
                >
                  Cancel
                </button>
              </>
            ) : (
              <div style={{ textAlign: 'center', padding: '1rem 0' }}>
                <div style={{ fontSize: '1.5rem', marginBottom: '1rem' }}>📍</div>
                <h3 style={{ fontSize: '1.1rem', fontWeight: 600, marginBottom: '0.75rem' }}>
                  Moving books...
                </h3>
                {batchProgress && (
                  <>
                    <div style={{
                      width: '100%', height: '8px', backgroundColor: '#e2e8f0',
                      borderRadius: '4px', overflow: 'hidden', marginBottom: '0.5rem',
                    }}>
                      <div style={{
                        height: '100%', backgroundColor: '#3b82f6', borderRadius: '4px',
                        width: `${(batchProgress.done / batchProgress.total) * 100}%`,
                        transition: 'width 0.2s',
                      }} />
                    </div>
                    <p style={{ fontSize: '0.85rem', color: '#64748b', margin: '0.25rem 0' }}>
                      {batchProgress.done} of {batchProgress.total} books moved — {Math.round((batchProgress.done / batchProgress.total) * 100)}%
                    </p>
                    {batchProgress.done > 0 && (() => {
                      const elapsed = (Date.now() - batchProgress.startedAt) / 1000
                      const perItem = elapsed / batchProgress.done
                      const remaining = Math.ceil(perItem * (batchProgress.total - batchProgress.done))
                      const mins = Math.floor(remaining / 60)
                      const secs = remaining % 60
                      return <p style={{ fontSize: '0.8rem', color: '#94a3b8', margin: 0 }}>~{mins > 0 ? `${mins}m ` : ''}{secs}s remaining</p>
                    })()}
                  </>
                )}
              </div>
            )}
          </div>
        </div>
      )}

      {/* ── Batch Move to Library Modal ── */}
      {batchAction === 'move-library' && (
        <div style={{
          position: 'fixed', inset: 0, backgroundColor: 'rgba(0,0,0,0.5)',
          display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1200,
        }} onClick={() => { if (!isBatchProcessing) setBatchAction(null) }}>
          <div style={{
            backgroundColor: 'white', borderRadius: '12px', padding: '2rem',
            maxWidth: '480px', width: '90%', boxShadow: '0 20px 60px rgba(0,0,0,0.3)',
          }} onClick={e => e.stopPropagation()}>
            {!isBatchProcessing ? (
              <>
                <h3 style={{ fontSize: '1.15rem', fontWeight: 700, marginBottom: '0.25rem' }}>
                  📚 Move {displayedBooks.length} Book{displayedBooks.length !== 1 ? 's' : ''} to Library
                </h3>
                <p style={{ color: '#64748b', fontSize: '0.85rem', marginBottom: '1rem' }}>
                  Choose a library for all books matching current filters.
                </p>

                <div style={{ marginBottom: '1rem' }}>
                  {libraries.map(lib => (
                    <button
                      key={lib.id}
                      onClick={() => handleBatchMoveToLibrary(displayedBooks.map(b => b.id), lib.id)}
                      style={{
                        display: 'flex', alignItems: 'center', gap: '0.5rem', width: '100%',
                        padding: '0.7rem 0.75rem', border: 'none', background: 'none',
                        cursor: selectedLibrary?.id === lib.id ? 'default' : 'pointer',
                        fontSize: '0.9rem', textAlign: 'left', borderRadius: '6px',
                        color: selectedLibrary?.id === lib.id ? '#16a34a' : '#1e293b',
                        fontWeight: selectedLibrary?.id === lib.id ? 600 : 400,
                        backgroundColor: selectedLibrary?.id === lib.id ? '#f0fdf4' : 'transparent',
                      }}
                      disabled={selectedLibrary?.id === lib.id}
                      onMouseEnter={e => { if (selectedLibrary?.id !== lib.id) e.currentTarget.style.backgroundColor = '#f1f5f9' }}
                      onMouseLeave={e => (e.currentTarget.style.backgroundColor = selectedLibrary?.id === lib.id ? '#f0fdf4' : 'transparent')}
                    >
                      📖 {lib.name}
                      {selectedLibrary?.id === lib.id && <span style={{ marginLeft: 'auto', fontSize: '0.75rem', color: '#16a34a' }}>current</span>}
                    </button>
                  ))}
                </div>

                <button
                  onClick={() => setBatchAction(null)}
                  style={{
                    width: '100%', padding: '0.75rem', borderRadius: '8px', border: '1px solid #e2e8f0',
                    backgroundColor: '#f8fafc', cursor: 'pointer', fontWeight: 600, color: '#64748b',
                  }}
                >
                  Cancel
                </button>
              </>
            ) : (
              <div style={{ textAlign: 'center', padding: '1rem 0' }}>
                <div style={{ fontSize: '1.5rem', marginBottom: '1rem' }}>📚</div>
                <h3 style={{ fontSize: '1.1rem', fontWeight: 600, marginBottom: '0.75rem' }}>
                  Moving books...
                </h3>
                {batchProgress && (
                  <>
                    <div style={{
                      width: '100%', height: '8px', backgroundColor: '#e2e8f0',
                      borderRadius: '4px', overflow: 'hidden', marginBottom: '0.5rem',
                    }}>
                      <div style={{
                        height: '100%', backgroundColor: '#3b82f6', borderRadius: '4px',
                        width: `${(batchProgress.done / batchProgress.total) * 100}%`,
                        transition: 'width 0.2s',
                      }} />
                    </div>
                    <p style={{ fontSize: '0.85rem', color: '#64748b', margin: '0.25rem 0' }}>
                      {batchProgress.done} of {batchProgress.total} books moved — {Math.round((batchProgress.done / batchProgress.total) * 100)}%
                    </p>
                    {batchProgress.done > 0 && (() => {
                      const elapsed = (Date.now() - batchProgress.startedAt) / 1000
                      const perItem = elapsed / batchProgress.done
                      const remaining = Math.ceil(perItem * (batchProgress.total - batchProgress.done))
                      const mins = Math.floor(remaining / 60)
                      const secs = remaining % 60
                      return <p style={{ fontSize: '0.8rem', color: '#94a3b8', margin: 0 }}>~{mins > 0 ? `${mins}m ` : ''}{secs}s remaining</p>
                    })()}
                  </>
                )}
              </div>
            )}
          </div>
        </div>
      )}
    </div>
  )
}

/**
 * The list view on a phone: one tap-sized row per book with its cover, title and the first
 * two columns the person chose, plus move-to-shelf and move-to-library buttons.
 * Removing a book or moving it to another household is on the book's own page.
 */
function PhoneBookList({ books, fields, highlight, onOpen, onMoveLocation, onMoveLibrary }: {
  books: Book[]
  fields: string[]
  highlight: boolean
  onOpen: (book: Book) => void
  onMoveLocation?: (book: Book, rect: DOMRect) => void
  onMoveLibrary?: (book: Book, rect: DOMRect) => void
}) {
  const text = (value: any): string => {
    if (value === null || value === undefined || value === '') return ''
    if (Array.isArray(value)) {
      return value.map(v => typeof v === 'object' ? (v.text || v.name || '') : v).filter(Boolean).join(', ')
    }
    if (typeof value === 'boolean') return value ? 'Yes' : 'No'
    if (typeof value === 'object') return ''
    return String(value)
  }

  const background = highlight ? '#fffbeb' : 'white'
  const actionStyle: CSSProperties = {
    width: 44, height: 44, flexShrink: 0, border: 'none', background: 'transparent',
    fontSize: '1.05rem', cursor: 'pointer', borderRadius: 8,
  }

  return (
    <div style={{ background: 'white', borderRadius: 10, border: '1px solid #e2e8f0', overflow: 'hidden' }}>
      {books.map((book) => {
        const details = fields.map(f => text((book as any)[f])).filter(Boolean).join(' · ')
        return (
          <div key={book.id} style={{ display: 'flex', alignItems: 'center', borderBottom: '1px solid #f1f5f9', background, paddingRight: 4 }}>
            <button
              type="button"
              data-book-id={book.id}
              onClick={() => onOpen(book)}
              style={{
                display: 'flex',
                alignItems: 'center',
                gap: '0.75rem',
                flex: 1,
                minWidth: 0,
                minHeight: 72,
                padding: '0.5rem 0.25rem 0.5rem 0.75rem',
                border: 'none',
                background: 'transparent',
                textAlign: 'left',
                cursor: 'pointer',
                font: 'inherit',
                color: 'inherit',
              }}
            >
              <PhoneCover book={book} />
              <span style={{ minWidth: 0, flex: 1 }}>
                <span style={{ display: 'block', fontWeight: 600, fontSize: '0.95rem', color: '#1e293b', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                  {book.title}
                </span>
                {details && (
                  <span style={{ display: 'block', fontSize: '0.8rem', color: '#64748b', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                    {details}
                  </span>
                )}
              </span>
            </button>
            {onMoveLocation && (
              <button type="button" aria-label={`Move ${book.title} to a shelf`} style={actionStyle}
                onClick={(e) => onMoveLocation(book, e.currentTarget.getBoundingClientRect())}>
                📍
              </button>
            )}
            {onMoveLibrary && (
              <button type="button" aria-label={`Move ${book.title} to another library`} style={actionStyle}
                onClick={(e) => onMoveLibrary(book, e.currentTarget.getBoundingClientRect())}>
                📚
              </button>
            )}
          </div>
        )
      })}
    </div>
  )
}

/** A book's cover that tries each fallback URL in turn and shows a plain box if none loads. */
function PhoneCover({ book }: { book: Book }) {
  // Repeated URLs are dropped, since retrying the same address wouldn't fire another error.
  const candidates = Array.from(
    new Set([book.coverImageUrl, ...(book.coverImageFallbacks ?? [])].filter((u): u is string => !!u)),
  )
  // Keyed by the URL list so a refreshed book with new covers starts again from the first one.
  return <PhoneCoverImage key={candidates.join('\n')} candidates={candidates} />
}

function PhoneCoverImage({ candidates }: { candidates: string[] }) {
  const [index, setIndex] = useState(0)
  const box: CSSProperties = { width: 40, height: 56, borderRadius: 3, flexShrink: 0, background: '#f1f5f9' }

  if (index >= candidates.length) {
    return <span aria-hidden="true" style={{ ...box, border: '1px solid #e2e8f0' }} />
  }
  return (
    <img
      src={candidates[index]}
      alt=""
      loading="lazy"
      onError={() => setIndex(i => i + 1)}
      style={{ ...box, objectFit: 'cover' }}
    />
  )
}

export default LibraryPage
