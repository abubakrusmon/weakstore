import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api } from '@/shared/api/client'
import { Link, Outlet, useLocation } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { SearchPanel } from '@/features/catalog/SearchPanel'
import { cartCount, useCart } from '@/features/cart/useCart'
import { useI18n, LANGS } from '@/shared/i18n/I18n'
import { LangMenu } from './LangMenu'
import { ProfileMenu } from './ProfileMenu'
import { HeaderSearch } from './HeaderSearch'
import { TabBar } from './TabBar'
import { useCompare } from '@/features/shopper/compareStore'
import '@/features/shopper/shopper.css'
import { usePhone } from '@/shared/lib/usePhone'
import { useTheme } from '@/shared/lib/theme'
import { MaintenanceGate } from '@/shared/ui/Maintenance'
import { Logo } from '@/shared/ui/Logo'
import { Icon } from '@/features/admin/icons'
import './layout.css'

const nav = [
  { to: '/', label: 'Главная', end: true },
  { to: '/catalog', label: 'Каталог', end: true },
  { to: '/catalog?cat=phones', label: 'Смартфоны', end: false },
  { to: '/catalog?cat=accessories', label: 'Аксессуары', end: false },
  { to: '/about', label: 'О нас', end: true },
]

function isActive(to: string, pathname: string, search: string) {
  const [path, query = ''] = to.split('?')
  if (pathname !== path) return false
  const want = new URLSearchParams(query).get('cat')
  const have = new URLSearchParams(search).get('cat')
  return (want ?? null) === (have ?? null)
}

export function ShopLayout() {
  const { user } = useAuth()
  const [menu, setMenu] = useState(false)
  const [search, setSearch] = useState(false)
  const loc = useLocation()
  const { theme, toggle } = useTheme()
  const { t, lang, setLang } = useI18n()
  const count = cartCount(useCart().cart)
  const phone = usePhone()
  const compared = useCompare().list.length
  useEffect(() => { setMenu(false); setSearch(false) }, [loc.pathname, loc.search])

  const shopNav = user ? nav : nav.filter((n) => n.to === '/' || n.to === '/about')

  return (
    <div className={phone ? (user ? 'shop-phone' : 'shop-phone guest') : undefined}>
      <header className="hdr">
        <div className="container hdr-in">
          <Link to="/" className="logo" aria-label={t('WeakStore, на главную')}><Logo /></Link>
          <nav className="nav" aria-label={t('Основная навигация')}>
            {shopNav.map((n) => <Link key={n.label} to={n.to} className={isActive(n.to, loc.pathname, loc.search) ? 'active' : undefined} aria-current={isActive(n.to, loc.pathname, loc.search) ? 'page' : undefined}>{t(n.label)}</Link>)}
          </nav>
          {user && <div className="hs-wrap"><HeaderSearch /></div>}
          <div className="hdr-actions">
            {!user && <span className="lang-hdr"><LangMenu /></span>}
            <button type="button" className="ib theme-btn" aria-label={theme === 'dark' ? t('Включить светлую тему') : t('Включить тёмную тему')} aria-pressed={theme === 'dark'} onClick={toggle}><Icon name={theme === 'dark' ? 'sun' : 'moon'} size={22} /></button>
            {user && (
              <button type="button" className="ib hs-ico" aria-label={t('Поиск')} aria-expanded={search} onClick={() => { setSearch(!search); setMenu(false) }}>
                <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="M20 20l-3.5-3.5" /></svg>
              </button>
            )}
            {user && !phone && (
              <Link to="/cart" className="ib cart-ib" aria-label={count > 0 ? `${t('Корзина, товаров:')} ${count}` : t('Корзина')}>
                <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M3 4h2.2l2.1 10.2a1.5 1.5 0 0 0 1.5 1.2h8.2a1.5 1.5 0 0 0 1.5-1.1L20 8H6.2" /><circle cx="9.5" cy="19.5" r="1.3" /><circle cx="17" cy="19.5" r="1.3" /></svg>
                {count > 0 && <span className="cart-badge cart-badge-abs" aria-hidden="true">{count}</span>}
              </Link>
            )}
            {user ? <ProfileMenu /> : <Link to="/login" className="ib">{t('Войти')}</Link>}
            {!phone && <button type="button" className="ib burger" aria-label={t('Меню')} aria-expanded={menu} aria-controls="mobile-menu" onClick={() => { setMenu(!menu); setSearch(false) }}><Icon name="menu" size={24} /></button>}
          </div>
        </div>
        {user && search && <SearchPanel onClose={() => setSearch(false)} />}
        {menu && !phone && (
          <nav id="mobile-menu" className="mobile-menu" aria-label={t('Мобильное меню')}>
            <div className="container">
              {shopNav.map((n) => <Link key={n.label} to={n.to} onClick={() => setMenu(false)}>{t(n.label)}</Link>)}
              <div className="lang-mob" role="group" aria-label={t('Язык')}>
                {LANGS.map((l) => (
                  <button key={l.code} type="button" className={l.code === lang ? 'lang-chip on' : 'lang-chip'} aria-pressed={l.code === lang} onClick={() => setLang(l.code)}>{l.label}</button>
                ))}
              </div>
            </div>
          </nav>
        )}
      </header>
      <main><MaintenanceGate off={/^\/(login|forgot-password|reset-password)/.test(loc.pathname)}><Outlet /></MaintenanceGate></main>
      <Footer shopNav={shopNav} />
      {user?.type === 'Customer' && compared > 0 && loc.pathname !== '/compare' && <Link to="/compare" className="cmp-bar">{t('Сравнить ({n})', { n: compared })}</Link>}
      {phone && user && <TabBar count={count} />}
    </div>
  )
}

function Footer({ shopNav }: { shopNav: typeof nav }) {
  const { t } = useI18n()
  // Страницы из админки («Политика конфиденциальности» и т. п.); без них подвал остаётся прежним.
  const pages = useQuery({ queryKey: ['store-pages'], queryFn: () => api<{ slug: string; title: string }[]>('/store/pages', { optional: true }), retry: false, staleTime: 300_000 })
  return (
    <footer className="ftr">
      <div className="container ftr-grid">
        <div>
          <Logo className="logo-lg" />
          <p className="slogan">{t('Твой стиль.')}<br />{t('Твои правила.')}</p>
        </div>
        <div>
          <h2>{t('Магазин')}</h2>
          {shopNav.map((n) => <Link key={n.label} to={n.to}>{t(n.label)}</Link>)}
        </div>
        <div>
          <h2>{t('Покупателям')}</h2>
          <Link to="/delivery">{t('Доставка и оплата')}</Link>
          <Link to="/warranty">{t('Гарантия и возврат')}</Link>
          <Link to="/account">{t('Личный кабинет')}</Link>
          {Array.isArray(pages.data) && pages.data.map((p) => <Link key={p.slug} to={`/pages/${p.slug}`}>{p.title}</Link>)}
        </div>
        <div>
          <h2>{t('Контакты')}</h2>
          <span>{t('[Телефон магазина]')}</span>
          <span>{t('[Адрес магазина]')}</span>
          <span>{t('[Часы работы]')}</span>
        </div>
      </div>
      <div className="container ftr-copy">{t('© WeakStore — телефоны и аксессуары')}</div>
    </footer>
  )
}
