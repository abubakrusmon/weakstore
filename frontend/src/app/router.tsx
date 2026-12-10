import { useState } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { createBrowserRouter, Navigate, Outlet, ScrollRestoration, type RouteObject } from 'react-router-dom'
import { ShopLayout } from './ShopLayout'
import { Placeholder } from '@/pages/Placeholder'
import { CatalogPage } from '@/features/catalog/CatalogPage'
import { ProductPage } from '@/features/product/ProductPage'
import { HomePage } from '@/features/home/HomePage'
import { I18nProvider } from '@/shared/i18n/I18n'
import { AuthProvider } from '@/features/auth/AuthContext'
import { GuestOnly, RequireAuth } from '@/features/auth/RequireAuth'
import { LoginPage } from '@/features/auth/LoginPage'
import { RegisterPage } from '@/features/auth/RegisterPage'
import { ForgotPasswordPage } from '@/features/auth/ForgotPasswordPage'
import { ResetPasswordPage } from '@/features/auth/ResetPasswordPage'
import { TwoFactorPage } from '@/features/auth/TwoFactorPage'
import { ConfirmEmailPage } from '@/features/auth/ConfirmEmailPage'
import { CartPage } from '@/features/cart/CartPage'
import { CheckoutPage } from '@/features/cart/CheckoutPage'
import { OrderDonePage } from '@/features/cart/OrderDonePage'
import { AboutPage, DeliveryPage, WarrantyPage } from '@/features/info/InfoPages'
import { TwoFactorSetupPage } from '@/features/auth/TwoFactorSetupPage'
import { AccountLayout } from '@/features/account/AccountLayout'
import { OrdersPage } from '@/features/account/OrdersPage'
import { OrderDetailPage } from '@/features/account/OrderDetailPage'
import { AddressesPage } from '@/features/account/AddressesPage'
import { BonusesPage } from '@/features/account/BonusesPage'
import { ProfilePage } from '@/features/account/ProfilePage'
import { ProfileHubPage } from '@/features/account/ProfileHubPage'
import { AdminLayout } from '@/features/admin/AdminLayout'
import { DashboardPage } from '@/features/admin/DashboardPage'
import { AdminOrdersPage } from '@/features/admin/AdminOrdersPage'
import { AdminOrderPage } from '@/features/admin/AdminOrderPage'
import { CouriersPage } from '@/features/admin/CouriersPage'
import { AdminProductsPage } from '@/features/admin/AdminProductsPage'
import { StockPage } from '@/features/admin/StockPage'
import { PromoPage } from '@/features/admin/PromoPage'
import { AdminsPage } from '@/features/admin/AdminsPage'
import { AuditPage } from '@/features/admin/AuditPage'
import { CourierLayout } from '@/features/courier/CourierLayout'
import { CourierOrdersPage } from '@/features/courier/CourierOrdersPage'
import { CourierOrderPage } from '@/features/courier/CourierOrderPage'
import { CourierShiftPage } from '@/features/courier/CourierShiftPage'
import { CourierStatsPage } from '@/features/courier/CourierStatsPage'

function Root() {
  const [client] = useState(() => new QueryClient({ defaultOptions: { queries: { retry: 1, staleTime: 30_000 } } }))
  return <QueryClientProvider client={client}><I18nProvider><AuthProvider><Outlet /></AuthProvider></I18nProvider></QueryClientProvider>
}

export const routes: RouteObject[] = [
  {
    element: <Root />,
    children: [
      {
        element: <RequireAuth roles={['Admin', 'SuperAdmin']} />,
        children: [
          {
            path: 'admin',
            element: <AdminLayout />,
            children: [
              { index: true, element: <DashboardPage /> },
              { path: 'orders', element: <AdminOrdersPage /> },
              { path: 'orders/:id', element: <AdminOrderPage /> },
              { path: 'couriers', element: <CouriersPage /> },
              { path: 'products', element: <AdminProductsPage /> },
              { path: 'stock', element: <StockPage /> },
              { path: 'promo', element: <PromoPage /> },
              {
                element: <RequireAuth roles={['SuperAdmin']} />,
                children: [{ path: 'admins', element: <AdminsPage /> }, { path: 'audit', element: <AuditPage /> }],
              },
            ],
          },
        ],
      },
      {
        element: <RequireAuth roles={['Courier']} />,
        children: [
          {
            path: 'courier',
            element: <CourierLayout />,
            children: [
              { index: true, element: <CourierOrdersPage /> },
              { path: 'orders/:id', element: <CourierOrderPage /> },
              { path: 'shift', element: <CourierShiftPage /> },
              { path: 'stats', element: <CourierStatsPage /> },
            ],
          },
        ],
      },
      {
        element: <ShopLayout />,
        children: [
          { index: true, element: <HomePage /> },
          {
            element: <RequireAuth />,
            children: [
              { path: 'catalog', element: <CatalogPage /> },
              { path: 'product/:slug', element: <ProductPage /> },
              { path: 'cart', element: <CartPage /> },
            ],
          },
          { path: 'about', element: <AboutPage /> },
          { path: 'delivery', element: <DeliveryPage /> },
          { path: 'warranty', element: <WarrantyPage /> },
          {
            element: <GuestOnly />,
            children: [
              { path: 'login', element: <LoginPage /> },
              { path: 'register', element: <RegisterPage /> },
              { path: 'forgot-password', element: <ForgotPasswordPage /> },
            ],
          },
          { path: 'login/2fa', element: <TwoFactorPage /> },
          { path: 'reset-password', element: <ResetPasswordPage /> },
          {
            element: <RequireAuth />,
            children: [{ path: '2fa/setup', element: <TwoFactorSetupPage /> }, { path: 'confirm-email', element: <ConfirmEmailPage /> }],
          },
          {
            element: <RequireAuth roles={['Customer']} />,
            children: [
              { path: 'account/menu', element: <ProfileHubPage /> },
              {
                path: 'account',
                element: <AccountLayout />,
                children: [
                  { index: true, element: <OrdersPage /> },
                  { path: 'orders/:id', element: <OrderDetailPage /> },
                  { path: 'addresses', element: <AddressesPage /> },
                  { path: 'bonuses', element: <BonusesPage /> },
                  { path: 'profile', element: <ProfilePage /> },
                ],
              },
              { path: 'checkout', element: <CheckoutPage /> },
              { path: 'order/:id/done', element: <OrderDonePage /> },
            ],
          },
          { path: 'superadmin', element: <Navigate to="/admin" replace /> },
          { path: '*', element: <Placeholder title="Страница не найдена" /> },
        ],
      },
    ],
  },
]

// Новая страница открывается сверху, «назад» возвращает прежнюю прокрутку.
// Только в приложении: тесты рендерят routes без data router, где ScrollRestoration не работает.
export const createRouter = () => createBrowserRouter([{ element: <><Outlet /><ScrollRestoration /></>, children: routes }])
