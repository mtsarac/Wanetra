import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { createBrowserRouter, Navigate, RouterProvider } from 'react-router'
import '@fontsource-variable/jetbrains-mono'
import { applyTheme, readTheme } from './lib/theme'
import AuthGate from './auth/AuthGate'
import AlertSettings from './AlertSettings'
import AppShell from './AppShell'
import ConnectivityPage from './connectivity/ConnectivityPage'
import DashboardPage from './dashboard/DashboardPage'
import DevicesPage from './devices/DevicesPage'
import HistoryPage from './HistoryPage'
import NotificationsPanel from './Notifications'
import SettingsPage from './SettingsPage'
import './index.css'
applyTheme(readTheme())

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      retry: 1,
      staleTime: 15_000,
    },
  },
})

const router = createBrowserRouter([
  {
    path: '/',
    element: <AppShell />,
    children: [
      { index: true, element: <DashboardPage /> },
      { path: 'connectivity', element: <ConnectivityPage /> },
      { path: 'devices', element: <DevicesPage /> },
      { path: 'history', element: <HistoryPage /> },
      { path: 'alerts', element: <AlertSettings /> },
      { path: 'notifications', element: <NotificationsPanel /> },
      { path: 'settings', element: <SettingsPage /> },
      { path: '*', element: <Navigate to="/" replace /> },
    ],
  },
])

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <AuthGate>
        <RouterProvider router={router} />
      </AuthGate>
    </QueryClientProvider>
  </StrictMode>,
)
