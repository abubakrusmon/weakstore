import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { awaitingPayment, canCancel, cartApi, methodLabel, payStatusLabel, statusLabel } from '@/features/cart/cartApi'
import { Button } from '@/shared/ui/Button'
import { dateTime, money } from '@/shared/lib/format'
import { Skeleton } from '@/shared/ui/Skeleton'

export function OrderDetailPage() {
  const { id = '' } = useParams()
  const qc = useQueryClient()
  const [receiptOpen, setReceiptOpen] = useState(false)
  const [err, setErr] = useState('')
  const q = useQuery({ queryKey: ['order', id], queryFn: () => cartApi.order(id), retry: false })
  const receipt = useQuery({ queryKey: ['receipt', id], queryFn: () => cartApi.receipt(id), enabled: receiptOpen, retry: false })
  const cancel = useMutation({
    mutationFn: () => cartApi.cancel(id),
    onSuccess: (o) => { qc.setQueryData(['order', id], o); void qc.invalidateQueries({ queryKey: ['orders'] }); setErr('') },
    onError: (e) => setErr(messageOf(e)),
  })
  const pay = useMutation({
    mutationFn: () => cartApi.pay(id),
    onSuccess: (r) => window.location.assign(r.url),
    onError: (e) => setErr(messageOf(e)),
  })

  if (q.isPending) return <Skeleton variant="list" />
  if (q.isError || !q.data) return <div className="acc-empty"><h2>Заказ не найден</h2><Link to="/account" className="btn btn-secondary">К заказам</Link></div>
  const o = q.data

  return (
    <article className="acc-order">
      <Link to="/account" className="acc-link">← Все заказы</Link>
      <h2>Заказ №{o.number} <span className="acc-badge">{statusLabel(o.status)}</span></h2>
      <p className="acc-sub">{o.createdAt ? dateTime(o.createdAt) : ''}</p>
      <dl className="acc-facts">
        <div><dt>Получатель</dt><dd>{o.contactName}, {o.contactPhone}</dd></div>
        <div><dt>Получение</dt><dd>{o.deliveryType === 'Courier' ? `Курьер: ${o.addressText ?? ''}` : 'Самовывоз'}</dd></div>
        <div><dt>Оплата</dt><dd>{methodLabel(o.paymentMethod)} — {payStatusLabel(o.paymentStatus)}</dd></div>
        {o.deliveryCode && <div><dt>Код вручения</dt><dd><strong>{o.deliveryCode}</strong> — назовите его курьеру</dd></div>}
      </dl>
      <ul className="acc-lines" aria-label="Состав заказа">
        {o.items.map((i) => <li key={i.variantId + i.sku}><span>{i.name} × {i.quantity}</span><span>{money(i.lineTotal)}</span></li>)}
      </ul>
      <dl className="cart-total">
        <div><dt>Товары</dt><dd>{money(o.subtotal)}</dd></div>
        {o.discount > 0 && <div><dt>Скидка</dt><dd>−{money(o.discount)}</dd></div>}
        <div><dt>Доставка</dt><dd>{o.deliveryPrice > 0 ? money(o.deliveryPrice) : 'бесплатно'}</dd></div>
        <div className="cart-total-main"><dt>Итого</dt><dd>{money(o.total)}</dd></div>
      </dl>

      {err && <p role="alert" className="form-error">{err}</p>}
      <div className="acc-actions">
        {awaitingPayment(o) && <Button onClick={() => pay.mutate()} disabled={pay.isPending}>Оплатить онлайн</Button>}
        {canCancel(o) && <Button variant="secondary" onClick={() => { if (window.confirm('Отменить заказ?')) cancel.mutate() }} disabled={cancel.isPending}>Отменить заказ</Button>}
        <Button variant="secondary" onClick={() => setReceiptOpen((v) => !v)} aria-expanded={receiptOpen}>{receiptOpen ? 'Скрыть квитанцию' : 'Квитанция'}</Button>
      </div>

      {receiptOpen && (
        <section className="acc-receipt" aria-label="Квитанция">
          {receipt.isPending && <Skeleton variant="form" />}
          {receipt.isError && <p role="alert" className="form-error">{messageOf(receipt.error)}</p>}
          {receipt.data && (
            <>
              <h3>Квитанция {receipt.data.number}</h3>
              <p className="acc-sub">Внутренний документ магазина, не фискальный чек · {dateTime(receipt.data.generatedAt)}</p>
              <ul className="acc-lines">
                {receipt.data.lines.map((l) => <li key={l.sku}><span>{l.name} × {l.quantity}</span><span>{money(l.lineTotal)}</span></li>)}
              </ul>
              <dl className="cart-total">
                <div><dt>Товары</dt><dd>{money(receipt.data.subtotal)}</dd></div>
                {receipt.data.promoDiscount > 0 && <div><dt>Промокод</dt><dd>−{money(receipt.data.promoDiscount)}</dd></div>}
                {receipt.data.bonusDiscount > 0 && <div><dt>Бонусы</dt><dd>−{money(receipt.data.bonusDiscount)}</dd></div>}
                <div><dt>Доставка</dt><dd>{money(receipt.data.deliveryPrice)}</dd></div>
                <div className="cart-total-main"><dt>Итого</dt><dd>{money(receipt.data.total)}</dd></div>
                <div><dt>Оплачено</dt><dd>{money(receipt.data.paidAmount)}</dd></div>
                {receipt.data.refundedAmount > 0 && <div><dt>Возвращено</dt><dd>{money(receipt.data.refundedAmount)}</dd></div>}
              </dl>
              <Button variant="secondary" onClick={() => window.print()}>Распечатать</Button>
            </>
          )}
        </section>
      )}

      {o.history && o.history.length > 0 && (
        <section aria-label="История статусов">
          <h3>История</h3>
          <ol className="acc-history">
            {o.history.map((h, i) => <li key={i}><span>{statusLabel(h.status)}</span><span className="acc-sub">{dateTime(h.createdAt)}</span></li>)}
          </ol>
        </section>
      )}
    </article>
  )
}
