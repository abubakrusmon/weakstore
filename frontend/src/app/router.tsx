import { lazy, useState } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { createBrowserRouter, Navigate, Outlet, ScrollRestoration, type RouteObject } from 'react-router-dom'
import { ShopLayout } from './ShopLayout'
import { Placeholder } from '@/pages/Placeholder'
import { CatalogPage } from '@/features/catalog/CatalogPage'
import { ProductPage } from '@/features/product/ProductPage'
import { HomePage } from '@/features/home/HomePage'
import { I18nProvider } from '@/shared/i18n/I18n'
import { AuthProvider } from '@/features/auth/AuthContext'
import { GuestOnly, PasswordGate, RequireAuth } from '@/features/auth/RequireAuth'
import { ChangePasswordPage } from '@/features/auth/ChangePasswordPage'
import { LoginPage } from '@/features/auth/LoginPage'
import { RegisterPage } from '@/features/auth/RegisterPage'
import { ForgotPasswordPage } from '@/features/auth/ForgotPasswordPage'
import { ResetPasswordPage } from '@/features/auth/ResetPasswordPage'
import { TwoFactorPage } from '@/features/auth/TwoFactorPage'
import { ConfirmEmailPage } from '@/features/auth/ConfirmEmailPage'
import { CartPage } from '@/features/cart/CartPage'
import { CheckoutPage } from '@/features/cart/CheckoutPage'
import { OrderDonePage } from '@/features/cart/OrderDonePage'
import { FavoritesPage } from '@/features/shopper/FavoritesPage'
import { ComparePage } from '@/features/shopper/ComparePage'
import { MyReviewsPage } from '@/features/shopper/MyReviewsPage'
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
import { StaticPage } from '@/features/info/StaticPage'
import { Realtime } from '@/shared/realtime/Realtime'
import { CourierLayout } from '@/features/courier/CourierLayout'
import { CourierOrdersPage } from '@/features/courier/CourierOrdersPage'
import { CourierOrderPage } from '@/features/courier/CourierOrderPage'
import { CourierShiftPage } from '@/features/courier/CourierShiftPage'
import { CourierStatsPage } from '@/features/courier/CourierStatsPage'
import { CourierRoutePage } from '@/features/courier/CourierRoutePage'
import { CourierChatPage } from '@/features/courier/CourierChatPage'
import { CourierNotificationsPage } from '@/features/courier/CourierNotificationsPage'

// Экраны панелей подгружаются по требованию: покупатель их не скачивает.
const DashboardPage = lazy(() => import('@/features/admin/DashboardPage').then((x) => ({ default: x.DashboardPage })))
const AdminOrdersPage = lazy(() => import('@/features/admin/AdminOrdersPage').then((x) => ({ default: x.AdminOrdersPage })))
const NewOrderPage = lazy(() => import('@/features/admin/NewOrderPage').then((x) => ({ default: x.NewOrderPage })))
const AdminOrderPage = lazy(() => import('@/features/admin/AdminOrderPage').then((x) => ({ default: x.AdminOrderPage })))
const CouriersPage = lazy(() => import('@/features/admin/CouriersPage').then((x) => ({ default: x.CouriersPage })))
const AdminProductsPage = lazy(() => import('@/features/admin/AdminProductsPage').then((x) => ({ default: x.AdminProductsPage })))
const ProductEditPage = lazy(() => import('@/features/admin/ProductEditPage').then((x) => ({ default: x.ProductEditPage })))
const StockPage = lazy(() => import('@/features/admin/StockPage').then((x) => ({ default: x.StockPage })))
const PromoPage = lazy(() => import('@/features/admin/PromoPage').then((x) => ({ default: x.PromoPage })))
const AdminsPage = lazy(() => import('@/features/admin/AdminsPage').then((x) => ({ default: x.AdminsPage })))
const AuditPage = lazy(() => import('@/features/admin/AuditPage').then((x) => ({ default: x.AuditPage })))
const FinancePage = lazy(() => import('@/features/admin/FinancePage').then((x) => ({ default: x.FinancePage })))
const CustomersPage = lazy(() => import('@/features/admin/CustomersPage').then((x) => ({ default: x.CustomersPage })))
const ReviewsPage = lazy(() => import('@/features/admin/ReviewsPage').then((x) => ({ default: x.ReviewsPage })))
const ZonesPage = lazy(() => import('@/features/admin/ZonesPage').then((x) => ({ default: x.ZonesPage })))
const DispatchPage = lazy(() => import('@/features/admin/DispatchPage').then((x) => ({ default: x.DispatchPage })))
const ReportsPage = lazy(() => import('@/features/admin/ReportsPage').then((x) => ({ default: x.ReportsPage })))
const BannersPage = lazy(() => import('@/features/admin/BannersPage').then((x) => ({ default: x.BannersPage })))
const CollectionsPage = lazy(() => import('@/features/admin/CollectionsPage').then((x) => ({ default: x.CollectionsPage })))
const DiscountsPage = lazy(() => import('@/features/admin/DiscountsPage').then((x) => ({ default: x.DiscountsPage })))
const ContentPages = lazy(() => import('@/features/admin/ContentPages').then((x) => ({ default: x.ContentPages })))
const TemplatesPage = lazy(() => import('@/features/admin/TemplatesPage').then((x) => ({ default: x.TemplatesPage })))
const CategoriesPage = lazy(() => import('@/features/admin/CategoriesPage').then((x) => ({ default: x.CategoriesPage })))
const ImportPage = lazy(() => import('@/features/admin/ImportPage').then((x) => ({ default: x.ImportPage })))
const CourierCardPage = lazy(() => import('@/features/admin/CourierCardPage').then((x) => ({ default: x.CourierCardPage })))
const ChatPage = lazy(() => import('@/features/admin/ChatPage').then((x) => ({ default: x.ChatPage })))
const RolesPage = lazy(() => import('@/features/admin/RolesPage').then((x) => ({ default: x.RolesPage })))
const SettingsPage = lazy(() => import('@/features/admin/SettingsPage').then((x) => ({ default: x.SettingsPage })))
const ApprovalsPage = lazy(() => import('@/features/admin/ApprovalsPage').then((x) => ({ default: x.ApprovalsPage })))

function Root() {
  const [client] = useState(() => new QueryClient({ defaultOptions: { queries: { retry: 1, staleTime: 30_000 } } }))
  return <QueryClientProvider client={client}><I18nProvider><AuthProvider><Realtime /><PasswordGate /></AuthProvider></I18nProvider></QueryClientProvider>
}

export const routes: RouteObject[] = [
  {
    element: <Root />,
    children: [
      // Отдельная страница без меню разделов: при временном пароле другие разделы недоступны.
      { element: <RequireAuth roles={['Admin', 'SuperAdmin']} />, children: [{ path: 'change-password', element: <ChangePasswordPage /> }] },
      {
        element: <RequireAuth roles={['Admin', 'SuperAdmin']} />,
        children: [
          {
            path: 'admin',
            element: <AdminLayout />,
            children: [
              { index: true, element: <DashboardPage /> },
              { path: 'orders', element: <AdminOrdersPage /> },
              { path: 'orders/new', element: <NewOrderPage /> },
              { path: 'orders/:id', element: <AdminOrderPage /> },
              { path: 'couriers', element: <CouriersPage /> },
              { path: 'couriers/:id', element: <CourierCardPage /> },
              { path: 'chat', element: <ChatPage /> },
              { path: 'dispatch', element: <DispatchPage /> },
              { path: 'customers', element: <CustomersPage /> },
              { path: 'reviews', element: <ReviewsPage /> },
              { path: 'zones', element: <ZonesPage /> },
              { path: 'products', element: <AdminProductsPage /> },
              { path: 'categories', element: <CategoriesPage /> },
              { path: 'products/import', element: <ImportPage /> },
              { path: 'products/new', element: <ProductEditPage /> },
              { path: 'products/:id', element: <ProductEditPage /> },
              { path: 'stock', element: <StockPage /> },
              { path: 'promo', element: <PromoPage /> },
              { path: 'reports', element: <ReportsPage /> },
              { path: 'finance', element: <FinancePage /> },
              { path: 'banners', element: <BannersPage /> },
              { path: 'collections', element: <CollectionsPage /> },
              { path: 'discounts', element: <DiscountsPage /> },
              { path: 'pages', element: <ContentPages /> },
              { path: 'templates', element: <TemplatesPage /> },
              {
                element: <RequireAuth roles={['SuperAdmin']} />,
                children: [
                  { path: 'admins', element: <AdminsPage /> }, { path: 'audit', element: <AuditPage /> },
                  { path: 'roles', element: <RolesPage /> }, { path: 'settings', element: <SettingsPage /> },
                  { path: 'approvals', element: <ApprovalsPage /> },
                ],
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
              { path: 'route', element: <CourierRoutePage /> },
              { path: 'chat', element: <CourierChatPage /> },
              { path: 'notifications', element: <CourierNotificationsPage /> },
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
          { path: 'pages/:slug', element: <StaticPage /> },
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
                  { path: 'reviews', element: <MyReviewsPage /> },
                  { path: 'profile', element: <ProfilePage /> },
                ],
              },
              { path: 'checkout', element: <CheckoutPage /> },
              { path: 'favorites', element: <FavoritesPage /> },
              { path: 'compare', element: <ComparePage /> },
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
