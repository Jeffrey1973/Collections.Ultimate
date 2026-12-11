import { useState, type CSSProperties } from 'react'
import { Book } from '../api/books'
import VirtualRows from './VirtualRows'

/**
 * The list view on a phone: one tap-sized row per book with its cover, title and the first
 * two columns the person chose, plus move-to-shelf and move-to-library buttons.
 * Removing a book or moving it to another household is on the book's own page.
 * Only the rows near the screen are drawn, so a library of any size scrolls smoothly.
 */
export default function PhoneBookList({ books, fields, highlight, onOpen, onMoveLocation, onMoveLibrary, onNearEnd, scrollToIndex }: {
  books: Book[]
  fields: string[]
  highlight: boolean
  /** Called as the reader nears the end of the loaded books, to load the next page. */
  onNearEnd?: () => void
  /** A book to bring to the middle of the screen, e.g. the one the reader came back from. */
  scrollToIndex?: number | null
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
    <VirtualRows
      count={books.length}
      estimateSize={73}
      getRowKey={(index) => books[index].id}
      onNearEnd={onNearEnd}
      scrollToIndex={scrollToIndex}
      style={{ background: 'white', borderRadius: 10, border: '1px solid #e2e8f0', overflow: 'hidden' }}
      renderRow={(index) => {
        const book = books[index]
        const details = fields.map(f => text((book as any)[f])).filter(Boolean).join(' · ')
        return (
          <div style={{ display: 'flex', alignItems: 'center', borderBottom: '1px solid #f1f5f9', background, paddingRight: 4 }}>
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
      }}
    />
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
