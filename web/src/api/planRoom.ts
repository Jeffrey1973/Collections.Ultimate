import type { HouseholdPlan } from './backend'

/**
 * How many more books a household can add, or null when its plan has no limit (or the plan
 * couldn't be loaded, in which case the server still has the final say when a book is saved).
 */
export function booksLeft(plan: HouseholdPlan | null | undefined): number | null {
  if (!plan || plan.bookLimit === null || plan.bookLimit === undefined) return null
  return Math.max(0, plan.bookLimit - plan.books)
}

/** The line shown on Add Book about the free limit, or null when there's nothing to say. */
export function addBookLimitLine(plan: HouseholdPlan | null | undefined): { text: string; full: boolean; low: boolean } | null {
  const left = booksLeft(plan)
  if (left === null || !plan || plan.bookLimit === null) return null
  const limit = plan.bookLimit.toLocaleString()
  if (left === 0) {
    return {
      text: `Your free plan is full: ${plan.books.toLocaleString()} of ${limit} books. The Family plan, coming soon, has no limit.`,
      full: true,
      low: true,
    }
  }
  return {
    text: `${left.toLocaleString()} ${left === 1 ? 'book' : 'books'} left on your free plan (${plan.books.toLocaleString()} of ${limit}).`,
    full: false,
    low: left <= 10,
  }
}

/**
 * What the import preview says when the free limit won't hold every row, or null when they all
 * fit. Rows that turn out to be duplicates are skipped and don't count, so this is the most
 * that can be added.
 */
export function importLimitLine(plan: HouseholdPlan | null | undefined, rows: number): { text: string; full: boolean } | null {
  const left = booksLeft(plan)
  if (left === null || !plan || plan.bookLimit === null || rows <= left) return null
  const limit = plan.bookLimit.toLocaleString()
  if (left === 0) {
    return {
      text: `Your free plan is full (${plan.books.toLocaleString()} of ${limit} books), so none of these rows can be added. The Family plan, coming soon, has no limit.`,
      full: true,
    }
  }
  return {
    text: `Your free plan has room for ${left.toLocaleString()} more ${left === 1 ? 'book' : 'books'}, so at most ${left.toLocaleString()} of these ${rows.toLocaleString()} rows will be added. The import stops when the plan is full.`,
    full: false,
  }
}
