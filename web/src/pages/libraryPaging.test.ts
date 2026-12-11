import { describe, expect, it } from 'vitest'
import { LIBRARY_PAGE_SIZE, MAX_RELOAD_ROWS, appendPage, collectAllIds, hasMorePages, reloadSize } from './libraryPaging'

const book = (id: string) => ({ id, title: `Book ${id}` })

describe('appendPage', () => {
  it('adds the new page after the books already shown', () => {
    const shown = [book('a'), book('b')]
    expect(appendPage(shown, [book('c'), book('d')]).map(b => b.id)).toEqual(['a', 'b', 'c', 'd'])
  })

  it('keeps a book once when the server sends it on two rows (a book in two series)', () => {
    const shown = [book('a'), book('b')]
    expect(appendPage(shown, [book('b'), book('c'), book('c')]).map(b => b.id)).toEqual(['a', 'b', 'c'])
  })

  it('leaves the list as it was when nothing new came', () => {
    const shown = [book('a')]
    expect(appendPage(shown, [])).toBe(shown)
    expect(appendPage(shown, [book('a')])).toBe(shown)
  })
})

describe('hasMorePages', () => {
  it('expects more after a full page and none after a short one', () => {
    expect(hasMorePages(100, 100)).toBe(true)
    expect(hasMorePages(99, 100)).toBe(false)
    expect(hasMorePages(0, 100)).toBe(false)
  })
})

describe('reloadSize', () => {
  it('reloads whole pages, at least one and at most the limit', () => {
    expect(reloadSize(0)).toBe(LIBRARY_PAGE_SIZE)
    expect(reloadSize(NaN)).toBe(LIBRARY_PAGE_SIZE)
    expect(reloadSize(100)).toBe(100)
    expect(reloadSize(101)).toBe(200)
    expect(reloadSize(350)).toBe(400)
    expect(reloadSize(50_000)).toBe(MAX_RELOAD_ROWS)
  })
})

describe('collectAllIds', () => {
  it('gathers every matching book across pages, not only the ones on screen', async () => {
    const all = Array.from({ length: 2_345 }, (_, i) => ({ itemId: `item-${i}` }))
    const calls: number[] = []
    const ids = await collectAllIds(async (skip, take) => {
      calls.push(skip)
      return { items: all.slice(skip, skip + take) }
    }, 1000)
    expect(ids).toHaveLength(2_345)
    expect(new Set(ids).size).toBe(2_345)
    expect(calls).toEqual([0, 1000, 2000])
  })

  it('counts a book on two rows once', async () => {
    const ids = await collectAllIds(async () => ({ items: [{ itemId: 'a' }, { itemId: 'a' }, { itemId: 'b' }] }), 1000)
    expect(ids).toEqual(['a', 'b'])
  })
})
