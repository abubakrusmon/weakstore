import { NavLink } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { homeFor } from '@/features/auth/roles'
import { useI18n } from '@/shared/i18n/I18n'
import { useAvatar } from '@/shared/lib/useAvatar'

const icon = (d: string) => (
  <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={d} /></svg>
)
const HOME = 'M3 11.5 12 4l9 7.5M5.5 10v10h13V10'
const GRID = 'M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z'
const CART = 'M3 4h2.2l2.1 10.2a1.5 1.5 0 0 0 1.5 1.2h8.2a1.5 1.5 0 0 0 1.5-1.1L20 8H6.2M9.5 19.5h.01M17 19.5h.01'
const USER = 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 20c1.5-3.5 4.5-5 8-5s6.500 1.500 8 5'

/** Нижняя панель на телефоне: главная, каталог, корзина, профиль. */
export function TabBar({ count }: { count: number }) {
  const { user } = useAuth()
  const { t } = useI18n()
  const { photo, initial } = useAvatar()
  const profileTo = !user ? '/login' : user.type === 'Customer' ? '/account/menu' : homeFor(user.type)

  return (
    <nav className="tabbar" aria-label={t('Нижнее меню')}>
      <NavLink to="/" end>{icon(HOME)}<span>{t('Главная')}</span></NavLink>
      {user && <NavLink to="/catalog">{icon(GRID)}<span>{t('Каталог')}</span></NavLink>}
      {user && (
        <NavLink to="/cart" aria-label={count > 0 ? `${t('Корзина, товаров:')} ${count}` : t('Корзина')}>
          <span className="tab-ic">{icon(CART)}{count > 0 && <span className="cart-badge" aria-hidden="true">{count}</span>}</span>
          <span>{t('Корзина')}</span>
        </NavLink>
      )}
      <NavLink to={profileTo}>
        {user ? <span className="tab-av">{photo ? <img src={photo} alt="" /> : initial}</span> : icon(USER)}
        <span>{user ? t('Профиль') : t('Войти')}</span>
      </NavLink>
    </nav>
  )
}
