import { Navigate, Outlet, useLocation } from 'react-router-dom'
import type { UserType } from '@/shared/api/types'
import { useAuth } from './AuthContext'
import { homeFor } from './roles'
import { Skeleton } from '@/shared/ui/Skeleton'
import { useI18n } from '@/shared/i18n/I18n'

/** Пускает только вошедших; при `roles` — только указанные типы пользователей. */
export function RequireAuth({ roles }: { roles?: UserType[] }) {
  const { t } = useI18n()
  const { status, user } = useAuth()
  const loc = useLocation()
  if (status === 'loading') return <div className="container" style={{ paddingTop: 64 }}><Skeleton variant="table" label={t('Загрузка…')} /></div>
  if (!user) return <Navigate to="/login" replace state={{ from: loc.pathname + loc.search }} />
  if (roles && !roles.includes(user.type)) return <Navigate to={homeFor(user.type)} replace />
  return <Outlet />
}

// Настройка 2FA — часть входа: сервер разрешает её и с временным паролем.
const OPEN_WITH_TEMPORARY_PASSWORD = ['/change-password', '/2fa/setup']

/** Пока пароль временный, любой переход ведёт на его смену. */
export function PasswordGate() {
  const { user, mustChangePassword } = useAuth()
  const { pathname } = useLocation()
  if (user && mustChangePassword && !OPEN_WITH_TEMPORARY_PASSWORD.includes(pathname)) return <Navigate to="/change-password" replace />
  return <Outlet />
}

/** Страницы входа/регистрации: вошедшего отправляем в его панель. */
export function GuestOnly() {
  const { t } = useI18n()
  const { status, user } = useAuth()
  const loc = useLocation()
  if (status === 'loading') return <div className="container" style={{ paddingTop: 64 }}><Skeleton variant="table" label={t('Загрузка…')} /></div>
  if (user) {
    // Только что зарегистрировались с e-mail — сразу ведём вводить 6-значный код из письма.
    const justRegistered = loc.pathname === '/register' && user.type === 'Customer' && !!user.email && !user.emailConfirmed
    return <Navigate to={justRegistered ? '/confirm-email' : homeFor(user.type)} replace />
  }
  return <Outlet />
}
