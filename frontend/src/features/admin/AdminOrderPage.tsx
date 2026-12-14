import { Select } from '@/shared/ui/Select'
import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { methodLabel, payStatusLabel, statusLabel } from '@/features/cart/cartApi'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { dateTime, money } from '@/shared/lib/format'
import { adminApi, courierStatusLabel, ORDER_STATUSES, tone, type AdminOrder } from './adminApi'
import { useI18n } from '@/shared/i18n/I18n'
import { OrderSerials } from './OrderSerials'
import { OrderContactForm } from './OrderContactForm'
import { Skeleton } from '@/shared/ui/Skeleton'

export function AdminOrderPage() {
  const { t } = useI18n()
  const { id = '' } = useParams()
  const { can } = useAuth()
  const qc = useQueryClient()
  const [err, setErr] = useState('')
  const [status, setStatus] = useState('')
  const [comment, setComment] = useState('')
  const [courierId, setCourierId] = useState('')
  const [amount, setAmount] = useState('')
  const [reason, setReason] = useState('')

  const q = useQuery({ queryKey: ['adm-order', id], queryFn: () => adminApi.order(id), retry: false })
  const couriers = useQuery({ queryKey: ['adm-couriers'], queryFn: adminApi.couriers, enabled: can('orders.assign_courier') && can('couriers.view'), retry: false })

  const done = (o: AdminOrder) => { qc.setQueryData(['adm-order', id], o); void qc.invalidateQueries({ queryKey: ['adm-orders'] }); setErr('') }
  const changeStatus = useMutation({ mutationFn: () => adminApi.changeStatus(id, status, comment.trim() || null), onSuccess: (o) => { done(o); setComment('') }, onError: (e) => setErr(messageOf(e)) })
  const assign = useMutation({ mutationFn: () => adminApi.assign(id, courierId), onSuccess: done, onError: (e) => setErr(messageOf(e)) })
  const refund = useMutation({
    mutationFn: () => adminApi.refund(id, amount.trim() ? Number(amount.replace(',', '.')) : null, reason.trim()),
    onSuccess: (o) => { done(o); setAmount(''); setReason('') }, onError: (e) => setErr(messageOf(e)),
  })

  if (q.isPending) return <Skeleton variant="form" />
  if (q.isError || !q.data) return <><Link to="/admin/orders" className="acc-link">{t('← Заказы')}</Link><p role="alert" className="form-error">{q.error ? messageOf(q.error) : t('Заказ не найден')}</p></>
  const o = q.data

  return (
    <article className="adm-detail">
      <Link to="/admin/orders" className="acc-link">{t('← Все заказы')}</Link>
      <h1>{t('Заказ №{n}', { n: o.number })} <span className={'pill ' + tone(o.status)}>{t(statusLabel(o.status))}</span></h1>
      <p className="adm-muted">{o.createdAt ? dateTime(o.createdAt) : ''}</p>
      <div className="adm-two">
        <section className="adm-panel">
          <h2>{t('Получатель')}</h2>
          <dl className="acc-facts">
            <div><dt>{t('Имя')}</dt><dd>{o.contactName}</dd></div>
            <div><dt>{t('Телефон')}</dt><dd>{o.contactPhone}</dd></div>
            <div><dt>{t('Получение')}</dt><dd>{o.deliveryType === 'Courier' ? `${t('Курьер')}: ${o.addressText ?? ''}` : t('Самовывоз')}</dd></div>
            {o.comment && <div><dt>{t('Комментарий')}</dt><dd>{o.comment}</dd></div>}
            <div><dt>{t('Оплата')}</dt><dd>{t(methodLabel(o.paymentMethod))} — {t(payStatusLabel(o.paymentStatus))}</dd></div>
          </dl>
          {can('orders.edit') && can('customers.view_personal_data') && !['PickedUp', 'OnTheWay', 'Delivered', 'PartiallyDelivered', 'Cancelled', 'Returned'].includes(o.status)
            && <OrderContactForm order={o} onSaved={done} />}
        </section>
        <section className="adm-panel">
          <h2>{t('Состав')}</h2>
          <ul className="acc-lines" aria-label={t('Состав заказа')}>{o.items.map((i) => <li key={i.variantId + i.sku}><span>{i.name} × {i.quantity}</span><span>{money(i.lineTotal)}</span></li>)}</ul>
          <dl className="cart-total">
            <div><dt>{t('Товары')}</dt><dd>{money(o.subtotal)}</dd></div>
            {o.discount > 0 && <div><dt>{t('Скидка')}</dt><dd>−{money(o.discount)}</dd></div>}
            <div><dt>{t('Доставка')}</dt><dd>{money(o.deliveryPrice)}</dd></div>
            <div className="cart-total-main"><dt>{t('Итого')}</dt><dd>{money(o.total)}</dd></div>
          </dl>
        </section>
      </div>

      {err && <p role="alert" className="form-error">{err}</p>}
      <div className="adm-two">
        {can('orders.edit') && (
          <section className="adm-panel">
            <h2>{t('Сменить статус')}</h2>
            <Select aria-label={t('Новый статус')} value={status} onChange={(e) => setStatus(e.target.value)}>
              <option value="">{t('Выберите статус')}</option>
              {ORDER_STATUSES.map((s) => <option key={s} value={s}>{t(statusLabel(s))}</option>)}
            </Select>
            <Input label={t('Комментарий')} value={comment} onChange={(e) => setComment(e.target.value)} />
            <Button disabled={!status || changeStatus.isPending} onClick={() => changeStatus.mutate()}>{t('Сменить статус')}</Button>
          </section>
        )}
        {can('orders.assign_courier') && (
          <section className="adm-panel">
            <h2>{t('Курьер')}</h2>
            <p className="adm-muted">{o.courierId ? t('Назначен: {name}', { name: couriers.data?.find((c) => c.id === o.courierId)?.name ?? o.courierId }) : t('Не назначен')}</p>
            <Select aria-label={t('Курьер')} value={courierId} onChange={(e) => setCourierId(e.target.value)}>
              <option value="">{t('Выберите курьера')}</option>
              {(couriers.data ?? []).filter((c) => !c.isBlocked).map((c) => <option key={c.id} value={c.id}>{c.name} — {t(courierStatusLabel(c.status))}</option>)}
            </Select>
            <Button disabled={!courierId || assign.isPending} onClick={() => assign.mutate()}>{t('Назначить')}</Button>
          </section>
        )}
        {can('payments.refund') && (
          <section className="adm-panel">
            <h2>{t('Возврат')}</h2>
            <Input label={t('Сумма (пусто — полностью)')} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
            <Input label={t('Причина')} value={reason} onChange={(e) => setReason(e.target.value)} />
            <Button variant="secondary" disabled={!reason.trim() || refund.isPending}
              onClick={() => { if (window.confirm(t('Оформить возврат?'))) refund.mutate() }}>{t('Оформить возврат')}</Button>
          </section>
        )}
      </div>

      {can('orders.edit') && <OrderSerials order={o} />}

      {o.history && o.history.length > 0 && (
        <section className="adm-panel">
          <h2>{t('История')}</h2>
          <ol className="acc-history">{o.history.map((h, i) => <li key={i}><span>{t(statusLabel(h.status))}{h.comment ? ` — ${h.comment}` : ''}</span><span className="adm-muted">{dateTime(h.createdAt)}</span></li>)}</ol>
        </section>
      )}
    </article>
  )
}
