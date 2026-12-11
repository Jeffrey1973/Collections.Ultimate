import type { ReactNode } from 'react'
import { BrowserRouter, Routes, Route, useLocation } from 'react-router-dom'
import Layout from './components/Layout.tsx'
import ProtectedRoute from './components/ProtectedRoute.tsx'
import EditRoute from './components/EditRoute.tsx'
import LoginPage from './pages/LoginPage.tsx'
import HomePage from './pages/HomePage.tsx'
import LibraryPage from './pages/LibraryPage.tsx'
import AddBookPage from './pages/AddBookPage.tsx'
import BookDetailPage from './pages/BookDetailPage.tsx'
import BookEditPage from './pages/BookEditPage.tsx'
import HouseholdManagementPage from './pages/HouseholdManagementPage.tsx'
import LibraryManagementPage from './pages/LibraryManagementPage.tsx'
import ImportBooksPage from './pages/ImportBooksPage.tsx'
import DuplicateReviewPage from './pages/DuplicateReviewPage.tsx'
import BatchEnrichmentPage from './pages/BatchEnrichmentPage.tsx'
import AccountPage from './pages/AccountPage.tsx'
import PrivacyPage from './pages/legal/PrivacyPage.tsx'
import TermsPage from './pages/legal/TermsPage.tsx'
import SupportPage from './pages/legal/SupportPage.tsx'
import InvitePage from './pages/InvitePage.tsx'
import PendingInviteRedirect from './components/PendingInviteRedirect.tsx'
import { HouseholdProvider } from './context/HouseholdContext.tsx'
import { LibraryProvider } from './context/LibraryContext.tsx'
import { useAuth } from './context/AuthContext.tsx'
import CompleteProfileModal from './components/CompleteProfileModal.tsx'
import ErrorBoundary from './components/ErrorBoundary.tsx'
import NotFoundPage from './pages/NotFoundPage.tsx'

/** Resets the crash screen when the person moves to another page. */
function PageErrorBoundary({ children }: { children: ReactNode }) {
  const location = useLocation()
  return <ErrorBoundary resetKey={location.pathname}>{children}</ErrorBoundary>
}

function AppContent() {
  const { user, needsProfileCompletion, updateUserProfile, skipProfileCompletion } = useAuth()

  // Only inside the signed-in app, so the public pages stay readable.
  const profileModal = needsProfileCompletion && (
    <CompleteProfileModal
      initialName={user?.displayName ?? ''}
      onComplete={(firstName, lastName, displayName) => {
        updateUserProfile(firstName, lastName, displayName)
      }}
      onSkip={skipProfileCompletion}
    />
  )

  return (
    <>
      <BrowserRouter>
        <PendingInviteRedirect />
        <Routes>
          {/* Public route — login page (no Layout chrome) */}
          <Route path="/login" element={<LoginPage />} />

          {/* Public pages — must open without signing in (App Store needs these links) */}
          <Route path="/privacy" element={<PrivacyPage />} />
          <Route path="/terms" element={<TermsPage />} />
          <Route path="/support" element={<SupportPage />} />

          {/* Family invite link — opens signed out too, keeps the link through sign-in */}
          <Route path="/invite/:token" element={<InvitePage />} />

          {/* Protected routes — require authentication when Auth0 is configured */}
          <Route path="*" element={
            <ProtectedRoute>
              {profileModal}
              <Layout>
                <PageErrorBoundary>
                <Routes>
                  <Route path="/" element={<HomePage />} />
                  <Route path="/library" element={<LibraryPage />} />
                  <Route path="/book/:id" element={<BookDetailPage />} />
                  <Route path="/book/:id/edit" element={<EditRoute><BookEditPage /></EditRoute>} />
                  <Route path="/add-book" element={<EditRoute><AddBookPage /></EditRoute>} />
                  <Route path="/households" element={<HouseholdManagementPage />} />
                  <Route path="/libraries" element={<LibraryManagementPage />} />
                  <Route path="/import" element={<EditRoute><ImportBooksPage /></EditRoute>} />
                  <Route path="/duplicates" element={<EditRoute><DuplicateReviewPage /></EditRoute>} />
                  <Route path="/enrich" element={<EditRoute><BatchEnrichmentPage /></EditRoute>} />
                  <Route path="/account" element={<AccountPage />} />
                  <Route path="*" element={<NotFoundPage />} />
                </Routes>
                </PageErrorBoundary>
              </Layout>
            </ProtectedRoute>
          } />
        </Routes>
      </BrowserRouter>
    </>
  )
}

function App() {
  return (
    <HouseholdProvider>
      <LibraryProvider>
        <AppContent />
      </LibraryProvider>
    </HouseholdProvider>
  )
}

export default App
