import { useEffect, useLayoutEffect, useRef, useState, type CSSProperties, type ReactNode } from 'react'
import { useWindowVirtualizer } from '@tanstack/react-virtual'

/**
 * Draws only the rows near the screen, for lists that scroll with the page.
 *
 * A library can hold thousands of books. Drawing every row makes a phone slow to open the
 * page and choppy to scroll, so this keeps about a screenful (plus a few rows above and below)
 * in the page at any time, whatever the list's length. Rows can be any height: each one is
 * measured once it is drawn.
 */
export interface VirtualRowsProps {
  /** How many rows the list has. */
  count: number
  /** A row's likely height in pixels, used until the row has been drawn and measured. */
  estimateSize: number
  /** Space between rows in pixels. */
  gap?: number
  /** Rows drawn beyond each edge of the screen, so a fast scroll doesn't show blank space. */
  overscan?: number
  /** Called when the list comes within `nearEndRows` rows of its end, to load the next page. */
  onNearEnd?: () => void
  nearEndRows?: number
  /** A row to bring to the middle of the screen once, e.g. the book the reader came back from. */
  scrollToIndex?: number | null
  /** Draws one row. */
  renderRow: (index: number) => ReactNode
  /** A stable key for a row, so React keeps the right row when the list changes. */
  getRowKey?: (index: number) => string | number
  style?: CSSProperties
  className?: string
}

export default function VirtualRows({
  count,
  estimateSize,
  gap = 0,
  overscan = 6,
  onNearEnd,
  nearEndRows = 15,
  scrollToIndex,
  renderRow,
  getRowKey,
  style,
  className,
}: VirtualRowsProps) {
  const listRef = useRef<HTMLDivElement>(null)

  // The list doesn't start at the top of the page, so tell the virtualizer where it begins.
  // Content above it (filters, banners) can change height, so check after every render and
  // whenever the window resizes.
  const [scrollMargin, setScrollMargin] = useState(0)
  const measureTop = () => {
    const el = listRef.current
    if (!el) return
    const top = Math.round(el.getBoundingClientRect().top + window.scrollY)
    setScrollMargin(prev => (Math.abs(prev - top) > 1 ? top : prev))
  }
  useLayoutEffect(measureTop)
  useEffect(() => {
    window.addEventListener('resize', measureTop)
    return () => window.removeEventListener('resize', measureTop)
  }, [])

  const virtualizer = useWindowVirtualizer({
    count,
    estimateSize: () => estimateSize,
    overscan,
    gap,
    scrollMargin,
    getItemKey: getRowKey,
  })

  const items = virtualizer.getVirtualItems()
  const lastIndex = items.length > 0 ? items[items.length - 1].index : -1

  // Ask for the next page as the reader nears the end, not when they hit it.
  const onNearEndRef = useRef(onNearEnd)
  onNearEndRef.current = onNearEnd
  useEffect(() => {
    if (count > 0 && lastIndex >= count - 1 - nearEndRows) onNearEndRef.current?.()
  }, [lastIndex, count, nearEndRows])

  // Bring a row into view once (each new index counts once).
  const scrolledTo = useRef<number | null>(null)
  useEffect(() => {
    if (scrollToIndex == null || scrollToIndex < 0 || scrollToIndex >= count) return
    if (scrolledTo.current === scrollToIndex) return
    scrolledTo.current = scrollToIndex
    virtualizer.scrollToIndex(scrollToIndex, { align: 'center' })
  }, [scrollToIndex, count, virtualizer])

  return (
    <div
      ref={listRef}
      className={className}
      data-virtual-rows={count}
      style={{ ...style, position: 'relative', height: virtualizer.getTotalSize() }}
    >
      {items.map(item => (
        <div
          key={item.key}
          data-index={item.index}
          ref={virtualizer.measureElement}
          style={{
            position: 'absolute',
            top: 0,
            left: 0,
            width: '100%',
            transform: `translateY(${item.start - virtualizer.options.scrollMargin}px)`,
          }}
        >
          {renderRow(item.index)}
        </div>
      ))}
    </div>
  )
}

/**
 * How many columns a CSS grid with `repeat(auto-fill, ...)` shows at its current width, read
 * from an empty probe element that has the grid's class. Lets a windowed list split books into
 * rows that match the grid's own columns at every screen size. Put `probeRef` on the probe.
 */
export function useGridColumns(): { probeRef: (el: HTMLElement | null) => void; columns: number; rowGap: number } {
  const [probe, setProbe] = useState<HTMLElement | null>(null)
  const [layout, setLayout] = useState({ columns: 1, rowGap: 0 })
  useLayoutEffect(() => {
    if (!probe) return
    const read = () => {
      const css = getComputedStyle(probe)
      const tracks = css.gridTemplateColumns.split(' ').filter(t => t && t !== 'none').length
      const columns = Math.max(1, tracks)
      const rowGap = parseFloat(css.rowGap) || 0
      setLayout(prev => (prev.columns === columns && prev.rowGap === rowGap ? prev : { columns, rowGap }))
    }
    read()
    if (typeof ResizeObserver === 'undefined') {
      window.addEventListener('resize', read)
      return () => window.removeEventListener('resize', read)
    }
    const observer = new ResizeObserver(read)
    observer.observe(probe)
    return () => observer.disconnect()
  }, [probe])
  return { probeRef: setProbe, ...layout }
}
