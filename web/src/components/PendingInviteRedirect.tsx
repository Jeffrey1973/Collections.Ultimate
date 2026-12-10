import { useEffect } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { useAuth } from '../context/AuthContext'
import { PENDING_INVITE_KEY } from '../pages/InvitePage'

/**
 * Signing in sends people back to the home page, so an invite link opened while signed
 * out would be lost. InvitePage keeps the link; once signed in, this takes them back to it once.
 */
export default function PendingInviteRedirect() {
  const { isAuthenticated, isLoading } = useAuth()
  const location = useLocation()
  const navigate = useNavigate()

  useEffect(() => {
    if (isLoading || !isAuthenticated) return
    if (location.pathname.startsWith('/invite/')) return
    const token = localStorage.getItem(PENDING_INVITE_KEY)
    if (!token) return
    // One-time return after sign-in; the invite page keeps nothing pending once it's open.
    localStorage.removeItem(PENDING_INVITE_KEY)
    navigate(`/invite/${token}`, { replace: true })
  }, [isAuthenticated, isLoading, location.pathname, navigate])

  return null
}
