import { useEffect, useRef, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useAvatar } from '@/shared/lib/useAvatar'
import { usePhone } from '@/shared/lib/usePhone'
import { useAuth } from '@/features/auth/AuthContext'
import { homeFor } from '@/features/auth/roles'
import { cartApi } from '@/features/cart/cartApi'
import { useI18n, LANGS } from '@/shared/i18n/I18n'
import { Icon } from '@/features/admin/icons'

/** Круглый аватар в шапке; по клику — меню с бонусами, ссылками на кабинет и выходом. */
export function ProfileMenu() {
  const { user, logout } = useAuth()
  const { t, lang, setLang } = useI18n()
  const [open, setOpen] = useState(false)
  const root = useRef<HTMLDivElement>(null)
  const loc = useLocation()
  const { photo, initial, error: err, busy, upload, remove } = useAvatar()
  const fileRef = useRef<HTMLInputElement>(null)
  const phone = usePhone()
  const nav = useNavigate()
  const customer = user?.type === 'Customer'
  const bonuses = useQuery({ queryKey: ['bonuses', user?.id], queryFn: cartApi.bonuses, enabled: open && customer, retry: false })

  useEffect(() => { setOpen(false) }, [loc.pathname])
  useEffect(() => {
    if (!open) return
    const off = (e: PointerEvent) => { if (!root.current?.contains(e.target as Node)) setOpen(false) }
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false) }
    document.addEventListener('pointerdown', off)
    document.addEventListener('keydown', esc)
    return () => { document.removeEventListener('pointerdown', off); document.removeEventListener('keydown', esc) }
  }, [open])

  if (!user) return null
  const links = customer
    ? [{ to: '/account', label: t('Заказы') }, { to: '/account/addresses', label: t('Адреса') }, { to: '/account/bonuses', label: t('Бонусы') }, { to: '/account/profile', label: t('Профиль') }]
    : [{ to: homeFor(user.type), label: t('Рабочий кабинет') }]

  return (
    <div className="pm" ref={root}>
      <button type="button" className="pm-av" aria-label={`${t('Профиль')}: ${user.name}`} aria-haspopup="menu" aria-expanded={open} onClick={() => (phone && customer ? nav('/account/menu') : setOpen(!open))}>{photo ? <img src={photo} alt="" /> : initial}</button>
      {open && (
        <div className="pm-pop" role="menu">
          <div className="pm-head">
            <button type="button" className="pm-av pm-av-lg pm-edit" aria-label={t('Сменить фото')} disabled={busy} onClick={() => fileRef.current?.click()}>
              {photo ? <img src={photo} alt="" /> : initial}
              <span className="pm-cam" aria-hidden="true"><Icon name="pencil" size={12} /></span>
            </button>
            <input ref={fileRef} type="file" accept="image/jpeg,image/png,image/webp" hidden onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void upload(f) }} />
            <div>
              <strong>{user.name}</strong>
              {user.email && <span className="pm-mail">{user.email}</span>}
            </div>
          </div>
          {(photo || err) && (
            <div className="pm-photo">
              {err && <span className="pm-err" role="alert">{err}</span>}
              {photo && <button type="button" className="pm-rm" disabled={busy} onClick={() => void remove()}>{t('Удалить фото')}</button>}
            </div>
          )}
          {customer && (
            <Link to="/account/bonuses" className="pm-bonus" role="menuitem">
              <span>{t('Бонусы')}</span>
              <strong>{bonuses.isPending ? '…' : bonuses.data?.isEnabled === false ? '—' : (bonuses.data?.balance ?? 0)}</strong>
            </Link>
          )}
          {links.map((l) => <Link key={l.to} to={l.to} role="menuitem" className="pm-item">{t(l.label)}</Link>)}
          <div className="pm-lang" role="group" aria-label={t('Язык')}>
            {LANGS.map((l) => <button key={l.code} type="button" className={l.code === lang ? 'lang-chip on' : 'lang-chip'} aria-pressed={l.code === lang} onClick={() => setLang(l.code)}>{l.label}</button>)}
          </div>
          <button type="button" role="menuitem" className="pm-item pm-out" onClick={() => void logout()}>{t('Выйти')}</button>
        </div>
      )}
    </div>
  )
}
