import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './index.css';
import App from './App.tsx';
import { AuthProvider } from './context/AuthContext';
import TokenBridge from './components/TokenBridge';
import ErrorBoundary from './components/ErrorBoundary';
import { installGlobalErrorReporting } from './api/errorReports';
import { DialogProvider } from './components/Dialogs';

installGlobalErrorReporting();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ErrorBoundary>
      <AuthProvider>
        <TokenBridge />
        <DialogProvider>
          <App />
        </DialogProvider>
      </AuthProvider>
    </ErrorBoundary>
  </StrictMode>
);
