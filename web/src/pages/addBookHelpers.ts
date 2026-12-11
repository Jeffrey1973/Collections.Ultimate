import type { Book } from '../api/books'
import { normalizeTitle, type DedupIndex } from '../api/backend'

/** The digits of an ISBN typed or scanned (hyphens and spaces dropped), or null if it isn't one. */
export function asIsbn(query: string): string | null {
  const cleaned = query.replace(/[\s-]/g, '').toUpperCase()
  return /^(\d{9}[\dX]|\d{13})$/.test(cleaned) ? cleaned : null
}

/** Why a book looks like one already in the library: the same ISBN, or the same title. */
export function duplicateReasons(book: Partial<Book>, index: DedupIndex): string[] {
  const reasons: string[] = []
  const isbns = [book.isbn13, book.isbn10, book.isbn]
    .map(v => (typeof v === 'string' ? v.trim() : ''))
    .filter((v, i, all) => v !== '' && all.indexOf(v) === i)
  for (const isbn of isbns) {
    if (index.identifiers.includes(isbn) || index.barcodes.includes(isbn)) reasons.push(`ISBN ${isbn} is already in your library`)
  }
  const title = typeof book.title === 'string' ? book.title.trim() : ''
  if (title && index.normalizedTitles.includes(normalizeTitle(title))) {
    reasons.push(`A book called "${title}" is already in your library`)
  }
  return reasons
}
