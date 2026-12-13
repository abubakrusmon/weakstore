import { Link, NavLink, Outlet } from 'react-router-dom'
import './account.css'
import { useI18n } from '@/shared/i18n/I18n'

const tabs = [
  { to: '/account', label: 'Заказы', end: true },
  { to: '/account/addresses', label: 'Адреса', end: false },
  { to: '/account/bonuses', label: 'Бонусы', end: false },
  { to: '/account/reviews', label: 'Отзывы', end: false },
  { to: '/account/profile', label: 'Профиль', end: false },
]

export function AccountLayout() {
  const { t } = useI18n()
  return (
    <section className="container account">
      <Link to="/account/menu" className="acc-link acc-back">{t('← Профиль')}</Link>
      <h1>{t('Личный кабинет')}</h1>
      <nav className="acc-tabs" aria-label={t('Разделы кабинета')}>
        {tabs.map((tb) => <NavLink key={tb.to} to={tb.to} end={tb.end} className={({ isActive }) => 'acc-tab' + (isActive ? ' active' : '')}>{t(tb.label)}</NavLink>)}
      </nav>
      <Outlet />
    </section>
  )
}
