import { useRef } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { cartApi } from '@/features/cart/cartApi'
import { useI18n, LANGS } from '@/shared/i18n/I18n'
import { useAvatar } from '@/shared/lib/useAvatar'
import { useTheme } from '@/shared/lib/theme'
import { Icon } from '@/features/admin/icons'
import './account.css'

const rows = [
  { to: '/account', title: 'Мои заказы', hint: 'Прежние и текущие' },
  { to: '/favorites', title: 'Избранное', hint: 'Отложенные товары' },
  { to: '/compare', title: 'Сравнение', hint: 'Модели рядом' },
  { to: '/account/reviews', title: 'Мои отзывы', hint: 'Оценки купленных товаров' },
  { to: '/account/addresses', title: 'Адреса', hint: 'Куда доставлять' },
  { to: '/account/bonuses', title: 'Бонусы', hint: 'Баланс и история' },
  { to: '/account/profile', title: 'Настройки', hint: 'Имя, e-mail, пароль, защита входа' },
]

/** Страница «Профиль» на телефоне: фото, бонусы и все разделы кабинета списком. */
export function ProfileHubPage() {
  const { user, logout } = useAuth()
  const { t, lang, setLang } = useI18n()
  const { theme, toggle } = useTheme()
  const { photo, initial, error, busy, upload, remove } = useAvatar()
  const file = useRef<HTMLInputElement>(null)
  const bonuses = useQuery({ queryKey: ['bonuses', user?.id], queryFn: cartApi.bonuses, retry: false })

  return (
    <section className="container hub">
      <div className="hub-head">
        <button type="button" className="hub-av" aria-label={t('Сменить фото')} disabled={busy} onClick={() => file.current?.click()}>
          {photo ? <img src={photo} alt="" /> : initial}
          <span className="pm-cam" aria-hidden="true"><Icon name="pencil" size={16} /></span>
        </button>
        <input ref={file} type="file" accept="image/jpeg,image/png,image/webp" hidden onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void upload(f) }} />
        <h1>{user?.name}</h1>
        <p className="muted">{user?.email ?? user?.phone}</p>
        {error && <p role="alert" className="form-error">{error}</p>}
        {photo && <button type="button" className="pm-rm" disabled={busy} onClick={() => void remove()}>{t('Удалить фото')}</button>}
      </div>

      <Link to="/account/bonuses" className="pm-bonus hub-bonus">
        <span>{t('Бонусы')}</span>
        <strong>{bonuses.isPending ? '…' : bonuses.data?.isEnabled === false ? '—' : (bonuses.data?.balance ?? 0)}</strong>
      </Link>

      <ul className="hub-list">
        {rows.map((r) => (
          <li key={r.to}><Link to={r.to}><span><strong>{t(r.title)}</strong><small>{t(r.hint)}</small></span><span aria-hidden="true">›</span></Link></li>
        ))}
      </ul>

      <div className="pm-lang" role="group" aria-label={t('Язык')}>
        {LANGS.map((l) => <button key={l.code} type="button" className={l.code === lang ? 'lang-chip on' : 'lang-chip'} aria-pressed={l.code === lang} onClick={() => setLang(l.code)}>{l.label}</button>)}
      </div>
      <button type="button" className="hub-btn" onClick={toggle}>{theme === 'dark' ? t('Светлая тема') : t('Тёмная тема')}</button>
      <button type="button" className="hub-btn hub-out" onClick={() => void logout()}>{t('Выйти')}</button>
    </section>
  )
}
