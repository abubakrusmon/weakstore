import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { dateTime } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'
import { shopperApi } from './shopperApi'
import './shopper.css'

const statusText: Record<string, string> = { Pending: 'На модерации', Published: 'Опубликован', Rejected: 'Отклонён' }

export function MyReviewsPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['my-reviews'], queryFn: shopperApi.myReviews, retry: false })
  const del = useMutation({ mutationFn: shopperApi.deleteReview, onSuccess: () => void qc.invalidateQueries({ queryKey: ['my-reviews'] }) })
  if (q.isPending) return <Skeleton variant="list" />
  if (q.isError) return <p role="alert" className="form-error">{messageOf(q.error)}</p>
  if (q.data.length === 0) return <Empty icon="star">{t('Вы ещё не оставляли отзывов.')}</Empty>
  return (
    <>
      {del.isError && <p role="alert" className="form-error">{messageOf(del.error)}</p>}
      <ul className="rv-mine">
        {q.data.map((r) => (
          <li key={r.id} className="acc-form">
            <Link to={`/product/${r.productSlug}`} className="acc-link">{r.productName}</Link>
            <p><span role="img" aria-label={t('Оценка {n} из 5', { n: r.rating })}>{'★'.repeat(r.rating)}{'☆'.repeat(5 - r.rating)}</span> · <span className="acc-badge">{t(statusText[r.status] ?? r.status)}</span></p>
            {r.text && <p>{r.text}</p>}
            {r.rejectReason && <p className="form-error">{r.rejectReason}</p>}
            <p className="acc-sub">{dateTime(r.createdAt)}</p>
            <button type="button" className="link-btn" onClick={() => { if (window.confirm(t('Удалить отзыв?'))) del.mutate(r.id) }}>{t('Удалить')}</button>
          </li>
        ))}
      </ul>
    </>
  )
}
