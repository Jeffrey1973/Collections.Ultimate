import { describe, expect, it } from 'vitest'
import { ApiError, isBookLimitError } from './backend'

describe('isBookLimitError', () => {
  it('is true only for the server refusing a book at the free limit', () => {
    expect(isBookLimitError(new ApiError('This library is full.', 402))).toBe(true)
    expect(isBookLimitError(new ApiError('Not allowed', 403))).toBe(false)
    expect(isBookLimitError(new Error('network'))).toBe(false)
    expect(isBookLimitError(null)).toBe(false)
  })
})
