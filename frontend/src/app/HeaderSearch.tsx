import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { catalogApi } from '@/features/catalog/catalogApi'
import { money } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'

/** Поле поиска прямо в шапке: пишешь сразу, снизу подсказки; Enter — полный каталог с запросом. */
export function HeaderSearch() {
  const { t } = useI18n()
  const nav = useNavigate()
  const loc = useLocation()
  const [text, setText] = useState('')
  const [q, setQ] = useState('')
  const [open, setOpen] = useState(false)
  const root = useRef<HTMLFormElement>(null)

  useEffect(() => { const id = setTimeout(() => setQ(text.trim()), 250); return () => clearTimeout(id) }, [text])
  useEffect(() => { setOpen(false) }, [loc.pathname, loc.search])
  useEffect(() => {
    const off = (e: PointerEvent) => { if (!root.current?.contains(e.target as Node)) setOpen(false) }
    document.addEventListener('pointerdown', off)
    return () => document.removeEventListener('pointerdown', off)
  }, [])

  const found = useQuery({ queryKey: ['suggest', q], queryFn: () => catalogApi.products({ search: q, pageSize: 5 }), enabled: q.length >= 2 })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!text.trim()) return
    nav(`/catalog?q=${encodeURIComponent(text.trim())}`)
    setOpen(false)
  }

  return (
    <form className="hs" role="search" ref={root} onSubmit={submit}>
      <svg className="hs-ic" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="M20 20l-3.5-3.5" /></svg>
      <input
        type="search" aria-label={t('Поиск')} placeholder={t('Поиск')} value={text} autoComplete="off"
        onChange={(e) => { setText(e.target.value); setOpen(true) }} onFocus={() => setOpen(true)} onKeyDown={(e) => { if (e.key === 'Escape') setOpen(false) }}
      />
      {open && q.length >= 2 && (
        <div className="hs-pop" aria-live="polite">
          {found.isLoading && <p className="hs-note">…</p>}
          {found.data && found.data.items.length === 0 && <p className="hs-note">{t('Ничего не найдено')}</p>}
          {found.data?.items.map((p) => (
            <Link key={p.id} to={`/product/${p.slug}`} className="hs-item" onClick={() => setOpen(false)}>
              <span className="hs-name">{p.name}</span><span className="hs-price">{money(p.priceFrom)}</span>
            </Link>
          ))}
          {found.data && found.data.total > found.data.items.length && (
            <Link to={`/catalog?q=${encodeURIComponent(q)}`} className="hs-all" onClick={() => setOpen(false)}>{t('Показать все')} ({found.data.total})</Link>
          )}
        </div>
      )}
    </form>
  )
}
