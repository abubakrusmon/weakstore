import { Link, NavLink, Outlet } from 'react-router-dom'
import './account.css'

const tabs = [
  { to: '/account', label: 'Заказы', end: true },
  { to: '/account/addresses', label: 'Адреса', end: false },
  { to: '/account/bonuses', label: 'Бонусы', end: false },
  { to: '/account/profile', label: 'Профиль', end: false },
]

export function AccountLayout() {
  return (
    <section className="container account">
      <Link to="/account/menu" className="acc-link acc-back">← Профиль</Link>
      <h1>Личный кабинет</h1>
      <nav className="acc-tabs" aria-label="Разделы кабинета">
        {tabs.map((t) => <NavLink key={t.to} to={t.to} end={t.end} className={({ isActive }) => 'acc-tab' + (isActive ? ' active' : '')}>{t.label}</NavLink>)}
      </nav>
      <Outlet />
    </section>
  )
}
