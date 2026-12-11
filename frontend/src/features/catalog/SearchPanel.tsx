import { useEffect, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import { money } from '@/shared/lib/format'
import { catalogApi } from './catalogApi'
import { Icon } from '@/features/admin/icons'
import './search.css'
import { useI18n } from '@/shared/i18n/I18n'

function useDebounced<T>(value: T, ms: number): T {
  const [v, setV] = useState(value)
  useEffect(() => { const t = setTimeout(() => setV(value), ms); return () => clearTimeout(t) }, [value, ms])
  return v
}

export function SearchPanel({ onClose }: { onClose: () => void }) {
  const { t } = useI18n()
  const nav = useNavigate()
  const [text, setText] = useState('')
  const q = useDebounced(text.trim(), 250)
  const found = useQuery({
    queryKey: ['suggest', q],
    queryFn: () => catalogApi.products({ search: q, pageSize: 4 }),
    enabled: q.length >= 2,
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!text.trim()) return
    nav(`/catalog?q=${encodeURIComponent(text.trim())}`)
    onClose()
  }

  return (
    <div className="search" role="search">
      <div className="container">
        <form onSubmit={submit} className="search-form">
          <label htmlFor="site-search" className="sr">{t('Поиск по каталогу')}</label>
          <input id="site-search" autoFocus type="search" placeholder={t('Модель, бренд или аксессуар')} value={text} onChange={(e) => setText(e.target.value)} autoComplete="off" />
          <button type="submit" className="search-go">{t('Найти')}</button>
          <button type="button" className="search-x" onClick={onClose} aria-label={t('Закрыть поиск')}><Icon name="close" size={20} /></button>
        </form>
        {q.length >= 2 && (
          <div className="suggest" aria-live="polite">
            {found.isLoading && <p className="muted">{t('Ищем…')}</p>}
            {found.data && found.data.items.length === 0 && <p className="muted">{t('Ничего не найдено. Попробуйте название бренда или модели.')}</p>}
            {found.data?.items.map((p) => (
              <Link key={p.id} to={`/product/${p.slug}`} onClick={onClose} className="suggest-item">
                <span>{p.name}</span><span className="muted">{t('от')} {money(p.priceFrom)}</span>
              </Link>
            ))}
          </div>
        )}
      </div>
    </div>
  )
}
