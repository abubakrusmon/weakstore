import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { messageOf } from '@/features/auth/errors'
import { courierApi, dushanbeTime } from './courierApi'
import { PushButton } from '@/shared/ui/PushButton'
import { LoadError, Loading } from './CourierUi'
import { useI18n } from '@/shared/i18n/I18n'
import { Empty } from '@/shared/ui/Empty'

const day = (iso: string) => new Date(iso).toLocaleDateString('ru-RU', { day: 'numeric', month: 'long', timeZone: 'Asia/Dushanbe' })

export function CourierNotificationsPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['courier', 'notifications'], queryFn: courierApi.notifications })
  const read = useMutation({
    mutationFn: (ids?: string[]) => courierApi.readNotifications(ids),
    networkMode: 'always',
    onSuccess: () => qc.invalidateQueries({ queryKey: ['courier', 'notifications'] }),
  })

  if (!q.data) return q.isLoading ? <Loading /> : <LoadError error={q.error} onRetry={() => void q.refetch()} />

  return (
    <>
      <h1 className="cr-h">{t('Уведомления')}</h1>
      <PushButton />
      {q.isError && <LoadError error={q.error} onRetry={() => void q.refetch()} />}
      {q.data.unread > 0 && <Button variant="secondary" full disabled={read.isPending} onClick={() => read.mutate(undefined)}>{t('Прочитать все')}</Button>}
      {read.isError && <p className="cr-err" role="alert">{messageOf(read.error)}</p>}
      {q.data.items.length === 0 && <Empty icon="bell">{t('Уведомлений пока нет.')}</Empty>}
      <ul className="cr-list cr-feed">
        {q.data.items.map((n) => (
          <li key={n.id} className={'cr-card' + (n.isRead ? '' : ' unread')}>
            <div className="cr-card-top">
              <b>{n.title}</b>
              <time className="cr-muted" dateTime={n.createdAt}>{day(n.createdAt)}, {dushanbeTime(n.createdAt)}</time>
            </div>
            <p className="cr-muted">{n.text}</p>
            <div className="cr-card-foot">
              {n.orderId && <Link className="cr-back" to={`/courier/orders/${n.orderId}`} onClick={() => { if (!n.isRead) read.mutate([n.id]) }}>{t('Открыть заказ')}</Link>}
              {!n.isRead && <button type="button" className="cr-link" aria-label={t('Отметить прочитанным: {name}', { name: n.title })} onClick={() => read.mutate([n.id])}>{t('Прочитано')}</button>}
            </div>
          </li>
        ))}
      </ul>
    </>
  )
}
