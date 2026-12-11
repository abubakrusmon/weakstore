import { Icon } from './icons'
import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Select } from '@/shared/ui/Select'
import { messageOf } from '@/features/auth/errors'
import { dateTime } from '@/shared/lib/format'
import { adminApi, type AdminReview } from './adminApi'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'

const label = (s: string) => ({ Pending: 'На модерации', Published: 'Опубликован', Rejected: 'Отклонён', Hidden: 'Скрыт' })[s] ?? s
const tone = (s: string) => (s === 'Published' ? 'ok' : s === 'Pending' ? 'warn' : 'bad')

export function ReviewsPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [status, setStatus] = useState('Pending')
  const [page, setPage] = useState(1)
  const [rejecting, setRejecting] = useState<AdminReview | null>(null)
  const [reason, setReason] = useState('')
  const [err, setErr] = useState('')
  const q = useQuery({ queryKey: ['adm-reviews', status, page], queryFn: () => adminApi.reviews({ status: status || undefined, page }), retry: false })
  const mod = useMutation({
    mutationFn: (v: { id: string; approve: boolean; reason: string | null }) => adminApi.moderateReview(v.id, v.approve, v.reason),
    onSuccess: () => { setErr(''); setRejecting(null); setReason(''); void qc.invalidateQueries({ queryKey: ['adm-reviews'] }); void qc.invalidateQueries({ queryKey: ['adm-dashboard'] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1

  return (
    <>
      <div className="adm-head"><h1>{t('Отзывы')}</h1></div>
      <div className="adm-filters">
        <Select aria-label={t('Статус отзыва')} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1) }}>
          <option value="Pending">{t('На модерации')}</option><option value="Published">{t('Опубликованные')}</option><option value="Rejected">{t('Отклонённые')}</option><option value="">{t('Все')}</option>
        </Select>
      </div>
      {err && <p role="alert" className="form-error">{err}</p>}
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && q.data.items.length === 0 && <Empty icon="receipt">{t('Отзывов нет.')}</Empty>}
      <div className="adm-list">
        {q.data?.items.map((r) => (
          <article key={r.id} className="adm-panel" aria-label={`${t('Отзыв')}: ${r.productName}`}>
            <div className="adm-head">
              <div><strong>{r.productName}</strong><div className="adm-muted">{r.userName} · {dateTime(r.createdAt)}</div></div>
              <span className={`pill ${tone(r.status)}`}>{t(label(r.status))}</span>
            </div>
            <div className="adm-stars" role="img" aria-label={t('Оценка {n} из 5', { n: r.rating })}>{[1, 2, 3, 4, 5].map((n) => <span key={n} className={n <= r.rating ? 'on' : undefined}><Icon name="star" /></span>)}</div>
            {r.text && <p style={{ margin: 0, whiteSpace: 'pre-wrap' }}>{r.text}</p>}
            {r.photoUrls.length > 0 && <div className="adm-photos">{r.photoUrls.map((u) => <a key={u} href={u} target="_blank" rel="noreferrer"><img src={u} alt={t('Фото из отзыва')} loading="lazy" /></a>)}</div>}
            {r.rejectReason && <p className="adm-muted">{t('Причина отклонения:')} {r.rejectReason}</p>}
            {rejecting?.id === r.id ? (
              <div className="adm-inline">
                <input aria-label={t('Причина отклонения')} placeholder={t('Причина (видна автору)')} value={reason} onChange={(e) => setReason(e.target.value)} style={{ width: 280 }} />
                <button type="button" className="adm-linkbtn" disabled={!reason.trim() || mod.isPending} onClick={() => mod.mutate({ id: r.id, approve: false, reason: reason.trim() })}>{t('Отклонить')}</button>
                <button type="button" className="adm-linkbtn" onClick={() => { setRejecting(null); setReason('') }}>{t('Отмена')}</button>
              </div>
            ) : (
              <div className="adm-inline">
                {r.status !== 'Published' && <button type="button" className="adm-linkbtn" disabled={mod.isPending} onClick={() => mod.mutate({ id: r.id, approve: true, reason: null })}>{t('Опубликовать')}</button>}
                {r.status !== 'Rejected' && <button type="button" className="adm-linkbtn" onClick={() => { setRejecting(r); setReason('') }}>{t('Отклонить…')}</button>}
              </div>
            )}
          </article>
        ))}
      </div>
      {pages > 1 && (
        <div className="adm-inline">
          <button type="button" className="adm-linkbtn" disabled={page <= 1} onClick={() => setPage(page - 1)}>{t('← Назад')}</button>
          <span className="adm-muted">{t('Страница {page} из {pages}', { page, pages })}</span>
          <button type="button" className="adm-linkbtn" disabled={page >= pages} onClick={() => setPage(page + 1)}>{t('Вперёд →')}</button>
        </div>
      )}
    </>
  )
}
