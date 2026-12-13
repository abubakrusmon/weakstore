import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import type { OrderItem } from '@/features/cart/cartApi'
import { Button } from '@/shared/ui/Button'
import { useI18n } from '@/shared/i18n/I18n'
import type { AdminOrder } from './adminApi'
import { opsApi, parseSerials } from './opsApi'

const OPEN = ['Created', 'AwaitingPayment', 'Paid', 'Confirmed', 'Assembling', 'ReadyForDelivery', 'AssignedToCourier']

function ItemSerials({ orderId, item, editable }: { orderId: string; item: OrderItem; editable: boolean }) {
  const { t } = useI18n()
  const { can } = useAuth()
  const qc = useQueryClient()
  const [text, setText] = useState('')
  const q = useQuery({ queryKey: ['adm-serials', item.variantId], queryFn: () => opsApi.serials(item.variantId), enabled: can('stock.view'), retry: false })
  const mine = (q.data?.items ?? []).filter((s) => s.orderId === orderId)
  const refresh = () => qc.invalidateQueries({ queryKey: ['adm-serials', item.variantId] })
  const assign = useMutation({ mutationFn: () => opsApi.assignSerials(orderId, item.id!, parseSerials(text)), onSuccess: () => { setText(''); void refresh() } })
  const release = useMutation({ mutationFn: (number: string) => opsApi.releaseSerials(orderId, [number]), onSuccess: () => void refresh() })
  const error = assign.error ?? release.error

  return (
    <li className="adm-serial">
      <strong>{item.name} × {item.quantity}</strong>
      {mine.length > 0 && (
        <ul className="adm-chips">
          {mine.map((s) => (
            <li key={s.id}>{s.number}
              {editable && <button type="button" aria-label={t('Открепить {n}', { n: s.number })} onClick={() => release.mutate(s.number)}>×</button>}
            </li>
          ))}
        </ul>
      )}
      {editable && (
        <div className="adm-op">
          <textarea rows={2} aria-label={t('IMEI для «{n}»', { n: item.name })} placeholder={t('Отсканируйте или введите номера')} value={text} onChange={(e) => setText(e.target.value)} />
          <span className="adm-inline"><Button variant="secondary" disabled={parseSerials(text).length === 0 || assign.isPending} onClick={() => assign.mutate()}>{t('Закрепить')}</Button></span>
        </div>
      )}
      {error && <p role="alert" className="form-error">{messageOf(error)}</p>}
    </li>
  )
}

/** Какие именно телефоны (IMEI) уходят по этому заказу. */
export function OrderSerials({ order }: { order: AdminOrder }) {
  const { t } = useI18n()
  const items = order.items.filter((i) => i.id)
  if (items.length === 0) return null
  return (
    <section className="adm-panel" aria-label={t('IMEI / серийные номера')}>
      <h2>{t('IMEI / серийные номера')}</h2>
      <p className="adm-muted">{t('Для телефонов и часов закрепите номера до выдачи курьеру. Аксессуарам они не нужны.')}</p>
      <ul className="adm-rows">{items.map((i) => <ItemSerials key={i.id} orderId={order.id} item={i} editable={OPEN.includes(order.status)} />)}</ul>
    </section>
  )
}
