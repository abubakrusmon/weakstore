import { useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { money } from '@/shared/lib/format'
import { awaitingPayment, cartApi, methodLabel, payStatusLabel, statusLabel } from './cartApi'
import { Skeleton } from '@/shared/ui/Skeleton'
import './cart.css'

export function OrderDonePage() {
  const { id = '' } = useParams()
  const loc = useLocation()
  const initialError = (loc.state as { paymentError?: string | null } | null)?.paymentError ?? ''
  const [payError, setPayError] = useState(initialError)
  const [busy, setBusy] = useState(false)
  const q = useQuery({ queryKey: ['order', id], queryFn: () => cartApi.order(id), retry: false })

  if (q.isPending) return <section className="container done"><Skeleton variant="list" /></section>
  if (q.isError || !q.data) {
    return (
      <section className="container done">
        <h1>Заказ не найден</h1>
        <Link to="/catalog" className="btn btn-primary">В каталог</Link>
      </section>
    )
  }
  const o = q.data

  const pay = async () => {
    setBusy(true); setPayError('')
    try { const r = await cartApi.pay(o.id); window.location.assign(r.url) } catch (e) { setPayError(messageOf(e)) } finally { setBusy(false) }
  }

  return (
    <section className="container done">
      <h1>Спасибо за заказ №{o.number}</h1>
      <p role="status">Мы приняли заказ и скоро свяжемся с вами. Статус можно смотреть в личном кабинете.</p>
      <p className="co-note">Статус: {statusLabel(o.status)} · Оплата: {methodLabel(o.paymentMethod)} ({payStatusLabel(o.paymentStatus)})</p>
      {awaitingPayment(o) && (
        <div className="co-code">
          {payError && <p role="alert" className="form-error">Не удалось создать платёж: {payError}. Заказ сохранён, оплатить можно позже.</p>}
          <Button onClick={() => void pay()} disabled={busy}>{busy ? 'Открываем оплату…' : 'Оплатить онлайн'}</Button>
        </div>
      )}
      <ul aria-label="Состав заказа">
        {o.items.map((i) => <li key={i.variantId + i.sku}><span>{i.name} × {i.quantity}</span><span>{money(i.lineTotal)}</span></li>)}
      </ul>
      <dl className="cart-total">
        <div><dt>Товары</dt><dd>{money(o.subtotal)}</dd></div>
        {o.discount > 0 && <div><dt>Скидка</dt><dd>−{money(o.discount)}</dd></div>}
        <div><dt>Доставка</dt><dd>{o.deliveryPrice > 0 ? money(o.deliveryPrice) : 'бесплатно'}</dd></div>
        <div className="cart-total-main"><dt>Итого</dt><dd>{money(o.total)}</dd></div>
      </dl>
      <div className="done-actions">
        <Link to="/catalog" className="btn btn-primary">Продолжить покупки</Link>
        <Link to={`/account/orders/${o.id}`} className="btn btn-secondary">Заказ в кабинете</Link>
      </div>
    </section>
  )
}
