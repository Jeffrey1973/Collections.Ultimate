/**
 * Helpers for loading the library a page at a time.
 *
 * The library page asks the server for 100 books at a time and loads the next 100 as the
 * reader scrolls, so a big library opens as fast as a small one.
 */

/** Books per request while scrolling. */
export const LIBRARY_PAGE_SIZE = 100

/**
 * The most books loaded at once when coming back to the list (so the reader lands on the book
 * they opened) or when reloading after an edit (so the list doesn't jump back to the top).
 */
export const MAX_RELOAD_ROWS = 2000

/** Books per request when gathering every match for an "apply to all" action. */
export const COLLECT_PAGE_SIZE = 1000

/**
 * Adds a new page to the books already shown. The server can return the same book on two rows
 * (a book in two series), so a book already in the list is kept once, where it first appeared.
 */
export function appendPage<T extends { id: string }>(existing: T[], incoming: T[]): T[] {
  if (incoming.length === 0) return existing
  const seen = new Set(existing.map(b => b.id))
  const added: T[] = []
  for (const book of incoming) {
    if (seen.has(book.id)) continue
    seen.add(book.id)
    added.push(book)
  }
  return added.length === 0 ? existing : existing.concat(added)
}

/** A full page means there may be more; a short one means this was the last. */
export function hasMorePages(rowsInPage: number, requested: number): boolean {
  return rowsInPage >= requested
}

/**
 * How many rows to ask for when reloading a list that already showed `rowsShown` rows: whole
 * pages, at least one page, and no more than MAX_RELOAD_ROWS.
 */
export function reloadSize(rowsShown: number): number {
  if (!Number.isFinite(rowsShown) || rowsShown <= LIBRARY_PAGE_SIZE) return LIBRARY_PAGE_SIZE
  const pages = Math.ceil(rowsShown / LIBRARY_PAGE_SIZE)
  return Math.min(pages * LIBRARY_PAGE_SIZE, MAX_RELOAD_ROWS)
}

/**
 * Gathers the ids of every book a search matches, page by page, for actions like "Move all to
 * location". These must act on every match, not only the books loaded on screen so far.
 */
export async function collectAllIds(
  fetchPage: (skip: number, take: number) => Promise<{ items: { itemId?: string; id?: string }[] }>,
  pageSize: number = COLLECT_PAGE_SIZE,
  maxRows: number = 100_000,
): Promise<string[]> {
  const ids: string[] = []
  const seen = new Set<string>()
  for (let skip = 0; skip < maxRows; skip += pageSize) {
    const page = await fetchPage(skip, pageSize)
    for (const item of page.items) {
      const id = item.itemId ?? item.id
      if (id && !seen.has(id)) {
        seen.add(id)
        ids.push(id)
      }
    }
    if (page.items.length < pageSize) break
  }
  return ids
}
