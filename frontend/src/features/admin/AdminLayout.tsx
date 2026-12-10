import { useEffect, useState } from 'react'
import { Link, NavLink, Outlet } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { Icon } from './icons'
import './admin.css'

const items = [
  { to: '/admin', label: 'Обзор', end: true, perm: null, icon: 'home' },
  { to: '/admin/orders', label: 'Заказы', end: false, perm: 'orders.view', icon: 'orders' },
  { to: '/admin/couriers', label: 'Курьеры', end: false, perm: 'couriers.view', icon: 'courier' },
  { to: '/admin/products', label: 'Товары', end: false, perm: 'products.view', icon: 'phone' },
  { to: '/admin/stock', label: 'Склад', end: false, perm: 'stock.view', icon: 'box' },
  { to: '/admin/promo', label: 'Промокоды', end: false, perm: 'promo.manage', icon: 'tag' },
] as const
const superItems = [
  { to: '/admin/admins', label: 'Админы', end: false, icon: 'users' },
  { to: '/admin/audit', label: 'Журнал действий', end: false, icon: 'log' },
] as const

export function AdminLayout() {
  const { user, can, logout } = useAuth()
  const [open, setOpen] = useState(false)
  useEffect(() => { document.title = 'WeakStore — панель управления' }, [])
  const isSuper = user?.type === 'SuperAdmin'
  const link = (i: { to: string; label: string; end: boolean; icon: string }) => (
    <NavLink key={i.to} to={i.to} end={i.end} onClick={() => setOpen(false)} className={({ isActive }) => 'adm-link' + (isActive ? ' active' : '')}>
      <Icon name={i.icon} />{i.label}
    </NavLink>
  )
  return (
    <div className="adm">
      <aside className={'adm-side' + (open ? ' open' : '')} aria-label="Меню панели">
        <Link to="/admin" className="adm-logo">WeakStore<small>{isSuper ? 'Супер-админ' : 'Админ'}</small></Link>
        <nav className="adm-nav">
          {items.filter((i) => !i.perm || can(i.perm)).map(link)}
          {isSuper && <><div className="adm-sep">Управление</div>{superItems.map(link)}</>}
        </nav>
        <Link to="/" className="adm-link adm-out"><Icon name="out" />На сайт</Link>
      </aside>
      <div className="adm-main">
        <header className="adm-top">
          <button type="button" className="adm-burger" aria-label="Меню" aria-expanded={open} onClick={() => setOpen(!open)}><Icon name="menu" size={22} /></button>
          <span className="adm-who"><span className="adm-ava" aria-hidden="true">{(user?.name ?? "?").slice(0, 1).toUpperCase()}</span>{user?.name}</span>
          <button type="button" className="btn btn-secondary" onClick={() => void logout()}>Выйти</button>
        </header>
        <main className="adm-content"><Outlet /></main>
      </div>
    </div>
  )
}
