import { act, render } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import VirtualRows from './VirtualRows'
import PhoneBookList from './PhoneBookList'
import type { Book } from '../api/books'

/**
 * Speed checks for big libraries. The test browser (jsdom) has no real layout, so every row
 * is given a fixed height and the window a phone-sized height; the checks are about how much
 * the list draws, which is what makes a real phone slow.
 */
const ROW_HEIGHT = 72
const SCREEN_HEIGHT = 800
const BIG_LIBRARY = 10_000

let scrollY = 0
function scrollTo(y: number) {
  scrollY = y
  act(() => { window.dispatchEvent(new Event('scroll')) })
}

beforeEach(() => {
  scrollY = 0
  Object.defineProperty(window, 'innerHeight', { configurable: true, value: SCREEN_HEIGHT })
  Object.defineProperty(window, 'scrollY', { configurable: true, get: () => scrollY })
  window.scrollTo = vi.fn() as unknown as typeof window.scrollTo
  // The page is as tall as the whole list, so a scroll to any row is possible.
  Object.defineProperty(document.documentElement, 'scrollHeight', {
    configurable: true, get: () => BIG_LIBRARY * ROW_HEIGHT + SCREEN_HEIGHT,
  })
  // Rows measure as ROW_HEIGHT; the list itself starts at the top of the page.
  vi.spyOn(HTMLElement.prototype, 'offsetHeight', 'get').mockImplementation(function (this: HTMLElement) {
    return this.hasAttribute('data-index') ? ROW_HEIGHT : 0
  })
  vi.spyOn(Element.prototype, 'getBoundingClientRect').mockImplementation(function (this: Element) {
    const height = this.hasAttribute('data-index') ? ROW_HEIGHT : 0
    return { x: 0, y: -scrollY, top: -scrollY, left: 0, right: 400, bottom: height - scrollY, width: 400, height, toJSON: () => ({}) } as DOMRect
  })
})

afterEach(() => {
  vi.restoreAllMocks()
})

const drawnRows = (container: HTMLElement) =>
  Array.from(container.querySelectorAll('[data-index]')).map(el => Number(el.getAttribute('data-index')))

const books = (count: number): Book[] =>
  Array.from({ length: count }, (_, i) => ({ id: `book-${i}`, title: `Book ${i}`, authors: [`Author ${i}`] }) as unknown as Book)

describe('VirtualRows with a 10,000-book library', () => {
  it('draws about a screenful of rows, not all 10,000', () => {
    const { container } = render(
      <VirtualRows count={BIG_LIBRARY} estimateSize={ROW_HEIGHT} renderRow={i => <div>Book {i}</div>} />,
    )
    const rows = drawnRows(container)
    expect(rows.length).toBeGreaterThan(SCREEN_HEIGHT / ROW_HEIGHT)   // the screen is filled
    expect(rows.length).toBeLessThanOrEqual(30)                      // and little more
    expect(rows[0]).toBe(0)
  })

  it('draws the same number of rows for 10,000 books as for 100', () => {
    const small = render(<VirtualRows count={100} estimateSize={ROW_HEIGHT} renderRow={i => <div>{i}</div>} />)
    const smallRows = drawnRows(small.container).length
    small.unmount()
    const big = render(<VirtualRows count={BIG_LIBRARY} estimateSize={ROW_HEIGHT} renderRow={i => <div>{i}</div>} />)
    expect(drawnRows(big.container).length).toBe(smallRows)
  })

  it('draws the rows around where the reader has scrolled to', () => {
    const { container } = render(
      <VirtualRows count={BIG_LIBRARY} estimateSize={ROW_HEIGHT} renderRow={i => <div>Book {i}</div>} />,
    )
    scrollTo(5_000 * ROW_HEIGHT)
    const rows = drawnRows(container)
    expect(rows).toContain(5_000)
    expect(rows).toContain(5_005)
    expect(rows.length).toBeLessThanOrEqual(30)
    expect(rows).not.toContain(0)
  })

  it('asks for the next page only as the reader nears the end', () => {
    const onNearEnd = vi.fn()
    render(
      <VirtualRows count={BIG_LIBRARY} estimateSize={ROW_HEIGHT} onNearEnd={onNearEnd} renderRow={i => <div>{i}</div>} />,
    )
    expect(onNearEnd).not.toHaveBeenCalled()
    scrollTo(5_000 * ROW_HEIGHT)
    expect(onNearEnd).not.toHaveBeenCalled()
    scrollTo((BIG_LIBRARY - 10) * ROW_HEIGHT - SCREEN_HEIGHT)
    expect(onNearEnd).toHaveBeenCalled()
  })

  it('brings the book the reader came back from into view', () => {
    render(
      <VirtualRows count={BIG_LIBRARY} estimateSize={ROW_HEIGHT} scrollToIndex={4_321} renderRow={i => <div>{i}</div>} />,
    )
    expect(window.scrollTo).toHaveBeenCalled()
    const calls = (window.scrollTo as unknown as ReturnType<typeof vi.fn>).mock.calls
    const target = calls[calls.length - 1][0] as ScrollToOptions
    // The row's middle sits in the middle of the screen.
    expect(target.top).toBeCloseTo(4_321 * ROW_HEIGHT + ROW_HEIGHT / 2 - SCREEN_HEIGHT / 2, -1)
  })
})

describe('PhoneBookList with a 10,000-book library', () => {
  it('opens quickly and draws only a screenful of books', () => {
    const started = performance.now()
    const { container, getByText } = render(
      <PhoneBookList books={books(BIG_LIBRARY)} fields={['authors']} highlight={false} onOpen={() => {}} />,
    )
    const elapsed = performance.now() - started
    expect(getByText('Book 0')).toBeTruthy()
    expect(drawnRows(container).length).toBeLessThanOrEqual(30)
    // Generous, for a slow test machine.
    expect(elapsed).toBeLessThan(1_000)
  })
})
