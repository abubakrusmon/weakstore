import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '@/shared/api/client'
import { Button } from '@/shared/ui/Button'
import { messageOf } from '@/features/auth/errors'
import { useAuth } from '@/features/auth/AuthContext'
import { useI18n } from '@/shared/i18n/I18n'

interface PublicReview { id: string; author: string; rating: number; text: string | null; createdAt: string }
interface ProductReviews { rating: number | null; count: number; canReview: boolean; items: PublicReview[] }

const path = (slug: string) => `/store/products/${encodeURIComponent(slug)}/reviews`
const date = (iso: string) => new Date(iso).toLocaleDateString()

function Stars({ value }: { value: number }) {
  return <span className="rv-stars" aria-hidden="true">{'★'.repeat(Math.round(value))}<i>{'★'.repeat(5 - Math.round(value))}</i></span>
}

/** Отзывы о товаре: список и форма. Оставить отзыв можно только после получения товара. */
export function Reviews({ slug }: { slug: string }) {
  const { t } = useI18n()
  const { user } = useAuth()
  const qc = useQueryClient()
  const list = useQuery({ queryKey: ['reviews', slug, user?.id ?? null], queryFn: () => api<ProductReviews>(path(slug)), retry: false })
  const [rating, setRating] = useState(0)
  const [text, setText] = useState('')
  const [err, setErr] = useState('')
  const send = useMutation({
    mutationFn: () => api(path(slug), { method: 'POST', body: { rating, text: text.trim() || null } }),
    onSuccess: () => { setRating(0); setText(''); void qc.invalidateQueries({ queryKey: ['reviews', slug] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  const submit = (e: FormEvent) => {
    e.preventDefault()
    setErr('')
    if (rating < 1) { setErr(t('Поставьте оценку от 1 до 5')); return }
    send.mutate()
  }

  const d = list.data
  return (
    <section className="pp-sec rv" aria-labelledby="rv-h">
      <h2 id="rv-h">{t('Отзывы')}{d && d.count > 0 && d.rating != null ? <small className="rv-avg"> <Stars value={d.rating} /> {d.rating} · {d.count}</small> : null}</h2>

      {send.isSuccess ? (
        <p className="rv-ok" role="status">{t('Спасибо! Отзыв появится после проверки.')}</p>
      ) : d?.canReview ? (
        <form className="rv-form" onSubmit={submit} noValidate>
          <div role="radiogroup" aria-label={t('Оценка')} className="rv-pick">
            {[1, 2, 3, 4, 5].map((n) => (
              <button key={n} type="button" role="radio" aria-checked={rating === n} aria-label={t('Оценка {n}', { n })}
                className={n <= rating ? 'on' : ''} onClick={() => setRating(n)}>★</button>
            ))}
          </div>
          <textarea value={text} maxLength={2000} rows={4} placeholder={t('Расскажите о товаре (необязательно)')}
            aria-label={t('Текст отзыва')} onChange={(e) => setText(e.target.value)} />
          {err && <p className="form-error" role="alert">{err}</p>}
          <Button type="submit" disabled={send.isPending}>{t('Оставить отзыв')}</Button>
        </form>
      ) : (
        <p className="rv-hint">{user ? t('Отзыв можно оставить после получения товара.') : t('Войдите, чтобы оставить отзыв после покупки.')}</p>
      )}

      {list.isError && <p role="alert" className="muted">{t('Не удалось загрузить отзывы.')}</p>}
      {d && (d.items ?? []).length === 0 && <p className="muted">{t('Отзывов пока нет.')}</p>}
      <ul className="rv-list">
        {(d?.items ?? []).map((r) => (
          <li key={r.id} className="rv-item">
            <div className="rv-top"><strong>{r.author}</strong><Stars value={r.rating} /><span className="muted">{date(r.createdAt)}</span></div>
            {r.text && <p>{r.text}</p>}
          </li>
        ))}
      </ul>
    </section>
  )
}
