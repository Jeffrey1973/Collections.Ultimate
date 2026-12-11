import { describe, expect, it } from 'vitest'
import { asIsbn, duplicateReasons } from './addBookHelpers'

describe('asIsbn', () => {
  it('reads a scanned or typed ISBN and ignores anything else', () => {
    expect(asIsbn('978-0-14-303943-3')).toBe('9780143039433')
    expect(asIsbn(' 0 14 303943 x ')).toBe('014303943X')
    expect(asIsbn('the hobbit')).toBeNull()
    expect(asIsbn('12345')).toBeNull()
  })
})

describe('duplicateReasons', () => {
  const index = { barcodes: ['9780000000002'], normalizedTitles: ['THE HOBBIT'], identifiers: ['9780261103344'] }

  it('flags a book whose ISBN or title is already in the library', () => {
    expect(duplicateReasons({ title: 'Something else', isbn13: '9780261103344' }, index))
      .toEqual(['ISBN 9780261103344 is already in your library'])
    expect(duplicateReasons({ title: 'Something else', isbn: '9780000000002' }, index))
      .toEqual(['ISBN 9780000000002 is already in your library'])
    expect(duplicateReasons({ title: '  The   Hobbit ' }, index))
      .toEqual(['A book called "The   Hobbit" is already in your library'])
  })

  it('names each ISBN once and says nothing for a new book', () => {
    expect(duplicateReasons({ title: 'New', isbn: '9780261103344', isbn13: '9780261103344' }, index)).toHaveLength(1)
    expect(duplicateReasons({ title: 'New book', isbn13: '9781111111111' }, index)).toEqual([])
  })
})
