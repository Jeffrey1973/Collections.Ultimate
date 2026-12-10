import { NavLink } from 'react-router-dom'

const tabs = [
  { to: '/', label: 'Home', icon: '🏠', end: true, editOnly: false },
  { to: '/library', label: 'Library', icon: '📚', end: false, editOnly: false },
  { to: '/add-book', label: 'Add', icon: '➕', end: false, editOnly: true },
  { to: '/households', label: 'Family', icon: '👪', end: false, editOnly: false },
  { to: '/account', label: 'Account', icon: '⚙️', end: false, editOnly: false },
]

/** Bottom tabs, shown only on phone-sized screens (see .mobile-tabbar in index.css). */
export default function MobileTabBar({ canEdit }: { canEdit: boolean }) {
  return (
    <nav className="mobile-tabbar" aria-label="Main">
      {tabs.filter((t) => canEdit || !t.editOnly).map((t) => (
        <NavLink
          key={t.to}
          to={t.to}
          end={t.end}
          className={({ isActive }) => `mobile-tab${isActive ? ' active' : ''}`}
        >
          <span aria-hidden="true" className="mobile-tab-icon">{t.icon}</span>
          <span>{t.label}</span>
        </NavLink>
      ))}
    </nav>
  )
}
