import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useStore } from '@/shared/config/useStore'
import { api } from '@/shared/api/client'
import { useI18n } from '@/shared/i18n/I18n'
import { Logo } from '@/shared/ui/Logo'
import './footer.css'

type NavItem = { to: string; label: string }

const icons = {
  pin: 'M12 21s-7-5.7-7-11.5a7 7 0 0 1 14 0C19 15.3 12 21 12 21Zm0-9a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5Z',
  phone: 'M5 4h4l2 5-2.5 1.5a11 11 0 0 0 5 5L15 13l5 2v4a2 2 0 0 1-2 2A16 16 0 0 1 3 6a2 2 0 0 1 2-2Z',
  mail: 'M4 5h16a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1Zm0 2 8 6 8-6',
  clock: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Zm0-14v5l3 2',
}

const Ico = ({ name }: { name: keyof typeof icons }) => (
  <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={icons[name]} /></svg>
)

export function Footer({ shopNav }: { shopNav: readonly NavItem[] }) {
  const { t } = useI18n()
  const shop = useStore()
  // Страницы из админки («Политика конфиденциальности» и т. п.); без них подвал остаётся прежним.
  const pages = useQuery({ queryKey: ['store-pages'], queryFn: () => api<{ slug: string; title: string }[]>('/store/pages', { optional: true }), retry: false, staleTime: 300_000 })
  const buyers = [
    { to: '/delivery', label: t('Доставка и оплата') },
    { to: '/warranty', label: t('Гарантия и возврат') },
    { to: '/account', label: t('Личный кабинет') },
    // Названия своих страниц админ пишет сам — словарь их не переводит.
    ...(Array.isArray(pages.data) ? pages.data.map((p) => ({ to: `/pages/${p.slug}`, label: p.title })) : []),
  ]
  return (
    <footer className="ftr">
      <div className="container ftr-grid">
        <div className="ftr-brand">
          <Logo className="logo-lg" />
          <p className="slogan">{t('Твой стиль.')}<br /><em>{t('Твои правила.')}</em></p>
        </div>
        <nav className="ftr-col" aria-label={t('Магазин')}>
          <h2>{t('Магазин')}</h2>
          {shopNav.map((n) => <Link key={n.label} to={n.to}>{t(n.label)}</Link>)}
        </nav>
        <nav className="ftr-col" aria-label={t('Покупателям')}>
          <h2>{t('Покупателям')}</h2>
          {buyers.map((n) => <Link key={n.to} to={n.to}>{n.label}</Link>)}
        </nav>
        <div className="ftr-contacts">
          <h2>{t('Контакты')}</h2>
          <span><Ico name="pin" />{t(shop.city)}{shop.address && `, ${shop.address}`}</span>
          {shop.phone && <a href={`tel:${shop.phone.replace(/[^+\d]/g, '')}`}><Ico name="phone" />{shop.phone}</a>}
          {shop.email && <a href={`mailto:${shop.email}`}><Ico name="mail" />{shop.email}</a>}
          {shop.workingHours && <span><Ico name="clock" />{shop.workingHours}</span>}
        </div>
      </div>
      <div className="container ftr-copy">
        <span>{t('© {name} — телефоны и аксессуары', { name: shop.name })}</span>
        <button type="button" onClick={() => window.scrollTo({ top: 0, behavior: 'smooth' })}>{t('Наверх')} <span aria-hidden="true">↑</span></button>
      </div>
    </footer>
  )
}
