import { Suspense, useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Link, NavLink, Outlet, useLocation } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { LangMenu } from '@/app/LangMenu'
import { useI18n } from '@/shared/i18n/I18n'
import { Icon } from './icons'
import { MaintenanceGate } from '@/shared/ui/Maintenance'
import { Logo } from '@/shared/ui/Logo'
import './admin.css'
import '@/shared/ui/panel.css'
import { useStore } from '@/shared/config/useStore'
import { useSegments } from '@/shared/lib/motion'

const items = [
  { to: '/admin', label: 'Обзор', end: true, perm: null, icon: 'home' },
  { to: '/admin/orders', label: 'Заказы', end: false, perm: 'orders.view', icon: 'orders' },
  { to: '/admin/dispatch', label: 'Диспетчерская', end: false, perm: 'couriers.view', icon: 'today' },
  { to: '/admin/couriers', label: 'Курьеры', end: false, perm: 'couriers.view', icon: 'courier' },
  { to: '/admin/chat', label: 'Чат с курьерами', end: false, perm: 'couriers.chat', icon: 'chat' },
  { to: '/admin/customers', label: 'Покупатели', end: false, perm: 'customers.view', icon: 'users' },
  { to: '/admin/reviews', label: 'Отзывы', end: false, perm: 'reviews.moderate', icon: 'receipt' },
  { to: '/admin/zones', label: 'Зоны и слоты', end: false, perm: ['delivery.zones.manage', 'delivery.slots.manage'], icon: 'box' },
  { to: '/admin/products', label: 'Товары', end: false, perm: 'products.view', icon: 'phone' },
  { to: '/admin/categories', label: 'Категории и бренды', end: false, perm: 'categories.manage', icon: 'tag' },
  { to: '/admin/stock', label: 'Склад', end: false, perm: 'stock.view', icon: 'box' },
  { to: '/admin/promo', label: 'Промокоды', end: false, perm: 'promo.manage', icon: 'tag' },
  { to: '/admin/discounts', label: 'Скидки', end: false, perm: 'discounts.manage', icon: 'tag' },
  { to: '/admin/banners', label: 'Баннеры', end: false, perm: 'banners.manage', icon: 'box' },
  { to: '/admin/collections', label: 'Подборки', end: false, perm: 'banners.manage', icon: 'box' },
  { to: '/admin/pages', label: 'Страницы сайта', end: false, perm: 'pages.manage', icon: 'log' },
  { to: '/admin/templates', label: 'Шаблоны уведомлений', end: false, perm: 'templates.manage', icon: 'bell' },
  { to: '/admin/finance', label: 'Финансы и выплаты', end: false, perm: 'couriers.payouts', icon: 'money' },
  { to: '/admin/reports', label: 'Отчёты', end: false, perm: ['reports.sales', 'reports.delivery'], icon: 'chart' },
] as { to: string; label: string; end: boolean; perm: string | string[] | null; icon: string }[]
const superItems = [
  { to: '/admin/admins', label: 'Админы', end: false, icon: 'users' },
  { to: '/admin/roles', label: 'Роли', end: false, icon: 'users' },
  { to: '/admin/approvals', label: 'Запросы на подтверждение', end: false, icon: 'alert' },
  { to: '/admin/settings', label: 'Настройки магазина', end: false, icon: 'box' },
  { to: '/admin/audit', label: 'Журнал действий', end: false, icon: 'log' },
] as const

export function AdminLayout() {
  const { user, can, logout } = useAuth()
  const { t } = useI18n()
  const [open, setOpen] = useState(false)
  const { name } = useStore()
  useEffect(() => { document.title = `${name} — панель управления` }, [name])
  const isSuper = user?.type === 'SuperAdmin'
  const { pathname } = useLocation()
  const navRef = useRef<HTMLElement>(null)
  const rootRef = useRef<HTMLDivElement>(null)
  useSegments(rootRef)
  const [pill, setPill] = useState<{ y: number; h: number } | null>(null)
  // Положение активного пункта меняется с адресом, правами и языком, поэтому сверяем после каждой отрисовки.
  const measurePill = useCallback(() => {
    const el = navRef.current?.querySelector<HTMLElement>('.adm-link.active')
    const next = el && el.offsetHeight ? { y: el.offsetTop, h: el.offsetHeight } : null
    setPill((p) => (p?.y === next?.y && p?.h === next?.h ? p : next))
  }, [])
  useLayoutEffect(measurePill, [measurePill, pathname, user, can, t])
  // Шрифт меню догружается позже и меняет высоту пунктов, тогда меряем заново.
  useEffect(() => {
    document.fonts?.addEventListener('loadingdone', measurePill)
    return () => document.fonts?.removeEventListener('loadingdone', measurePill)
  }, [measurePill])
  // Список разделов длиннее экрана: активный пункт должен быть виден.
  useEffect(() => {
    const nav = navRef.current
    if (!nav || !pill) return
    if (pill.y < nav.scrollTop) nav.scrollTop = pill.y
    else if (pill.y + pill.h > nav.scrollTop + nav.clientHeight) nav.scrollTop = pill.y + pill.h - nav.clientHeight
  }, [pill])
  const link = (i: { to: string; label: string; end: boolean; icon: string }) => (
    <NavLink key={i.to} to={i.to} end={i.end} onClick={() => setOpen(false)} className={({ isActive }) => 'adm-link' + (isActive ? ' active' : '')}>
      <Icon name={i.icon} />{t(i.label)}
    </NavLink>
  )
  return (
    <div className="adm" ref={rootRef}>
      <div className={'adm-shade' + (open ? ' open' : '')} aria-hidden="true" onClick={() => setOpen(false)} />
      <aside className={'adm-side' + (open ? ' open' : '')} aria-label={t('Меню панели')}>
        <Link to="/admin" className="adm-logo"><Logo /><small>{t(isSuper ? 'Супер-админ' : 'Админ')}</small></Link>
        <nav className={'adm-nav' + (pill ? ' has-pill' : '')} ref={navRef}>
          {pill && <span className="adm-pill" aria-hidden="true" style={{ height: pill.h, transform: `translateY(${pill.y}px)` }} />}
          {items.filter((i) => !i.perm || [i.perm].flat().some((p) => can(p))).map(link)}
          {isSuper && <><div className="adm-sep">{t('Управление')}</div>{superItems.map(link)}</>}
        </nav>
        <Link to="/" className="adm-link adm-out"><Icon name="out" />{t('На сайт')}</Link>
      </aside>
      <div className="adm-main">
        <header className="adm-top">
          <button type="button" className="adm-burger" aria-label={t('Меню')} aria-expanded={open} onClick={() => setOpen(!open)}><Icon name="menu" size={22} /></button>
          <span className="adm-who"><span className="adm-ava" aria-hidden="true">{(user?.name ?? "?").slice(0, 1).toUpperCase()}</span>{user?.name}</span>
          <LangMenu />
          <Link to="/change-password" className="adm-linkbtn">{t('Сменить пароль')}</Link>
          <button type="button" className="btn btn-secondary" onClick={() => void logout()}>{t('Выйти')}</button>
        </header>
        <main className="adm-content"><MaintenanceGate><Suspense fallback={<Skeleton variant="table" />}><Outlet /></Suspense></MaintenanceGate></main>
      </div>
    </div>
  )
}
