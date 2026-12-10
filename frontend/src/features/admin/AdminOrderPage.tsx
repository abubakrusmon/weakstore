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

export function AdminOrderPage() {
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

  if (q.isPending) return <p aria-busy="true">Загрузка…</p>
  if (q.isError || !q.data) return <><Link to="/admin/orders" className="acc-link">← Заказы</Link><p role="alert" className="form-error">{q.error ? messageOf(q.error) : 'Заказ не найден'}</p></>
  const o = q.data

  return (
    <article className="adm-detail">
      <Link to="/admin/orders" className="acc-link">← Все заказы</Link>
      <h1>Заказ №{o.number} <span className={'pill ' + tone(o.status)}>{statusLabel(o.status)}</span></h1>
      <p className="adm-muted">{o.createdAt ? dateTime(o.createdAt) : ''}</p>
      <div className="adm-two">
        <section className="adm-panel">
          <h2>Получатель</h2>
          <dl className="acc-facts">
            <div><dt>Имя</dt><dd>{o.contactName}</dd></div>
            <div><dt>Телефон</dt><dd>{o.contactPhone}</dd></div>
            <div><dt>Получение</dt><dd>{o.deliveryType === 'Courier' ? `Курьер: ${o.addressText ?? ''}` : 'Самовывоз'}</dd></div>
            {o.comment && <div><dt>Комментарий</dt><dd>{o.comment}</dd></div>}
            <div><dt>Оплата</dt><dd>{methodLabel(o.paymentMethod)} — {payStatusLabel(o.paymentStatus)}</dd></div>
          </dl>
        </section>
        <section className="adm-panel">
          <h2>Состав</h2>
          <ul className="acc-lines" aria-label="Состав заказа">{o.items.map((i) => <li key={i.variantId + i.sku}><span>{i.name} × {i.quantity}</span><span>{money(i.lineTotal)}</span></li>)}</ul>
          <dl className="cart-total">
            <div><dt>Товары</dt><dd>{money(o.subtotal)}</dd></div>
            {o.discount > 0 && <div><dt>Скидка</dt><dd>−{money(o.discount)}</dd></div>}
            <div><dt>Доставка</dt><dd>{money(o.deliveryPrice)}</dd></div>
            <div className="cart-total-main"><dt>Итого</dt><dd>{money(o.total)}</dd></div>
          </dl>
        </section>
      </div>

      {err && <p role="alert" className="form-error">{err}</p>}
      <div className="adm-two">
        {can('orders.edit') && (
          <section className="adm-panel">
            <h2>Сменить статус</h2>
            <Select aria-label="Новый статус" value={status} onChange={(e) => setStatus(e.target.value)}>
              <option value="">Выберите статус</option>
              {ORDER_STATUSES.map((s) => <option key={s} value={s}>{statusLabel(s)}</option>)}
            </Select>
            <Input label="Комментарий" value={comment} onChange={(e) => setComment(e.target.value)} />
            <Button disabled={!status || changeStatus.isPending} onClick={() => changeStatus.mutate()}>Сменить статус</Button>
          </section>
        )}
        {can('orders.assign_courier') && (
          <section className="adm-panel">
            <h2>Курьер</h2>
            <p className="adm-muted">{o.courierId ? `Назначен: ${couriers.data?.find((c) => c.id === o.courierId)?.name ?? o.courierId}` : 'Не назначен'}</p>
            <Select aria-label="Курьер" value={courierId} onChange={(e) => setCourierId(e.target.value)}>
              <option value="">Выберите курьера</option>
              {(couriers.data ?? []).filter((c) => !c.isBlocked).map((c) => <option key={c.id} value={c.id}>{c.name} — {courierStatusLabel(c.status)}</option>)}
            </Select>
            <Button disabled={!courierId || assign.isPending} onClick={() => assign.mutate()}>Назначить</Button>
          </section>
        )}
        {can('payments.refund') && (
          <section className="adm-panel">
            <h2>Возврат</h2>
            <Input label="Сумма (пусто — полностью)" inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
            <Input label="Причина" value={reason} onChange={(e) => setReason(e.target.value)} />
            <Button variant="secondary" disabled={!reason.trim() || refund.isPending}
              onClick={() => { if (window.confirm('Оформить возврат?')) refund.mutate() }}>Оформить возврат</Button>
          </section>
        )}
      </div>

      {o.history && o.history.length > 0 && (
        <section className="adm-panel">
          <h2>История</h2>
          <ol className="acc-history">{o.history.map((h, i) => <li key={i}><span>{statusLabel(h.status)}{h.comment ? ` — ${h.comment}` : ''}</span><span className="adm-muted">{dateTime(h.createdAt)}</span></li>)}</ol>
        </section>
      )}
    </article>
  )
}
