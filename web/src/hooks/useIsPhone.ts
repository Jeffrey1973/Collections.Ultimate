import { useEffect, useState } from 'react'

/** Matches the CSS phone breakpoint in index.css. */
export const PHONE_QUERY = '(max-width: 640px)'

/** True on a phone-sized screen; updates when the window is resized or rotated. */
export function useIsPhone(): boolean {
  const [isPhone, setIsPhone] = useState(
    () => typeof window !== 'undefined' && window.matchMedia(PHONE_QUERY).matches,
  )

  useEffect(() => {
    const query = window.matchMedia(PHONE_QUERY)
    const update = () => setIsPhone(query.matches)
    update()
    query.addEventListener('change', update)
    return () => query.removeEventListener('change', update)
  }, [])

  return isPhone
}
