import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { cartApi, type Order } from '@/features/cart/cartApi'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { dateTime } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { LiveMap } from '@/shared/ui/LiveMap'
import { shopperApi } from './shopperApi'
import './shopper.css'

const ON_THE_ROAD = ['AssignedToCourier', 'PickedUp', 'OnTheWay']

/** Курьер в пути, повтор заказа и оценка доставки. */
export function OrderExtras({ order }: { order: Order }) {
  const { t } = useI18n()
  const nav = useNavigate()
  const qc = useQueryClient()
  const onRoad = order.deliveryType === 'Courier' && ON_THE_ROAD.includes(order.status)
  const track = useQuery({ queryKey: ['tracking', order.id], queryFn: () => shopperApi.tracking(order.id), enabled: onRoad, refetchInterval: 20_000, retry: false })

  const repeat = useMutation({
    mutationFn: async () => {
      let added = 0
      let failed: unknown = null
      for (const i of order.items) {
        try { await cartApi.add(i.variantId, i.quantity); added++ } catch (e) { failed = e }
      }
      if (added === 0) throw failed
    },
    onSuccess: async () => { await qc.invalidateQueries({ queryKey: ['cart'] }); nav('/cart') },
  })

  const [score, setScore] = useState(0)
  const [comment, setComment] = useState('')
  const rate = useMutation({ mutationFn: () => shopperApi.rateDelivery(order.id, score, comment.trim() || null) })
  const rateable = order.deliveryType === 'Courier' && ['Delivered', 'PartiallyDelivered'].includes(order.status)
  const tr = track.data

  return (
    <>
      {onRoad && tr && (
        <section className="acc-form" aria-label={t('Где курьер')}>
          <h3>{t('Где курьер')}</h3>
          {tr.courierName && <p>{t('Курьер: {a}', { a: tr.courierName })}</p>}
          {tr.arrivedAt ? <p><strong>{t('Курьер на месте')}</strong></p>
            : tr.etaMinutes != null ? <p><strong>{t('Будет примерно через {m} мин', { m: tr.etaMinutes })}</strong></p>
              : tr.dueAt ? <p>{t('Ожидайте к {d}', { d: dateTime(tr.dueAt) })}</p> : null}
          {!!tr.stopsBefore && <p className="co-note">{t('Заказов перед вашим: {n}', { n: tr.stopsBefore })}</p>}
          {tr.lat != null && tr.lng != null && (
            <LiveMap label={t('Курьер на карте')} points={[{ id: 'courier', lat: tr.lat, lng: tr.lng, kind: 'courier', label: tr.courierName ?? t('Курьер') }]} />
          )}
          {tr.lat != null && tr.lng != null && (
            <a className="btn btn-secondary" target="_blank" rel="noreferrer"
              href={`https://www.openstreetmap.org/?mlat=${tr.lat}&mlon=${tr.lng}#map=16/${tr.lat}/${tr.lng}`}>{t('Показать на карте')}</a>
          )}
        </section>
      )}

      {repeat.isError && <p role="alert" className="form-error">{messageOf(repeat.error)}</p>}
      <div className="acc-actions"><Button variant="secondary" disabled={repeat.isPending} onClick={() => repeat.mutate()}>{t('Повторить заказ')}</Button></div>

      {rateable && (
        <section className="acc-form" aria-label={t('Оценка доставки')}>
          <h3>{t('Оценка доставки')}</h3>
          {rate.isSuccess ? <p role="status">{t('Спасибо за оценку!')}</p> : (
            <>
              <div className="rate" role="group" aria-label={t('Оценка доставки')}>
                {[1, 2, 3, 4, 5].map((n) => (
                  <button key={n} type="button" className={n <= score ? 'on' : ''} aria-pressed={score === n} aria-label={t('Оценка {n} из 5', { n })} onClick={() => setScore(n)}>★</button>
                ))}
              </div>
              <Input label={t('Комментарий')} value={comment} onChange={(e) => setComment(e.target.value)} maxLength={500} />
              {rate.isError && <p role="alert" className="form-error">{messageOf(rate.error)}</p>}
              <Button disabled={!score || rate.isPending} onClick={() => rate.mutate()}>{t('Отправить оценку')}</Button>
            </>
          )}
        </section>
      )}
    </>
  )
}
