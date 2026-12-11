import { Component, type ErrorInfo, type ReactNode } from 'react'
import { reportClientError } from '../api/errorReports'

interface ErrorBoundaryProps {
  children: ReactNode
  /** When this changes (for example the page address), the boundary tries again. */
  resetKey?: string
}

interface ErrorBoundaryState {
  hasError: boolean
}

/**
 * Catches a crash in the page below it and shows a friendly message with a way
 * out, instead of leaving a blank white screen.
 */
export default class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
  state: ErrorBoundaryState = { hasError: false }

  static getDerivedStateFromError(): ErrorBoundaryState {
    return { hasError: true }
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error('Page crashed:', error, info.componentStack)
    reportClientError('render', error)
  }

  componentDidUpdate(prevProps: ErrorBoundaryProps) {
    if (this.state.hasError && prevProps.resetKey !== this.props.resetKey) {
      this.setState({ hasError: false })
    }
  }

  render() {
    if (!this.state.hasError) return this.props.children

    return (
      <div role="alert" style={{ maxWidth: '32rem', margin: '3rem auto', padding: '1.5rem', textAlign: 'center' }}>
        <h2 style={{ marginTop: 0 }}>Something went wrong on this page</h2>
        <p style={{ color: '#64748b' }}>
          Your books are safe. Try again, or go back to the home page.
        </p>
        <div style={{ display: 'flex', gap: '0.75rem', justifyContent: 'center', flexWrap: 'wrap' }}>
          <button className="btn btn-primary" onClick={() => window.location.reload()}>
            Try again
          </button>
          <a className="btn btn-secondary" href="/">
            Go home
          </a>
        </div>
      </div>
    )
  }
}
