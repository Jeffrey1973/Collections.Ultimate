import { describe, expect, it } from 'vitest'
import { ApiError, isBookLimitError, type HouseholdPlan } from './backend'
import { addBookLimitLine, booksLeft, importLimitLine } from './planRoom'

describe('isBookLimitError', () => {
  it('is true only for the server refusing a book at the free limit', () => {
    expect(isBookLimitError(new ApiError('This library is full.', 402))).toBe(true)
    expect(isBookLimitError(new ApiError('Not allowed', 403))).toBe(false)
    expect(isBookLimitError(new Error('network'))).toBe(false)
    expect(isBookLimitError(null)).toBe(false)
  })
})

const free = (books: number): HouseholdPlan =>
  ({ plan: 'Free', source: null, expiresUtc: null, bookLimit: 100, books })
const family: HouseholdPlan = { plan: 'Family', source: 'complimentary', expiresUtc: null, bookLimit: null, books: 4000 }

describe('free limit lines', () => {
  it('counts the books left, and has no limit on Family or before the plan loads', () => {
    expect(booksLeft(free(40))).toBe(60)
    expect(booksLeft(free(130))).toBe(0)
    expect(booksLeft(family)).toBeNull()
    expect(booksLeft(null)).toBeNull()
  })

  it('tells Add Book how many are left, and when the plan is full', () => {
    expect(addBookLimitLine(family)).toBeNull()
    expect(addBookLimitLine(free(40))).toMatchObject({ full: false, low: false, text: '60 books left on your free plan (40 of 100).' })
    expect(addBookLimitLine(free(99))).toMatchObject({ full: false, low: true, text: '1 book left on your free plan (99 of 100).' })
    expect(addBookLimitLine(free(100))?.full).toBe(true)
  })

  it('warns the import preview only when the rows will not all fit', () => {
    expect(importLimitLine(free(40), 60)).toBeNull()
    expect(importLimitLine(family, 5000)).toBeNull()
    expect(importLimitLine(free(40), 300)?.text).toContain('at most 60 of these 300 rows')
    expect(importLimitLine(free(100), 3)?.full).toBe(true)
  })
})
