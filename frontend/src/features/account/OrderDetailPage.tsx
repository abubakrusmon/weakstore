import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { awaitingPayment, canCancel, cartApi, methodLabel, payStatusLabel, statusLabel } from '@/features/cart/cartApi'
import { Button } from '@/shared/ui/Button'
import { dateTime, money } from '@/shared/lib/format'
import { Skeleton } from '@/shared/ui/Skeleton'
import { useI18n } from '@/shared/i18n/I18n'
import { OrderExtras } from '@/features/shopper/OrderExtras'

export function OrderDetailPage() {
  const { t } = useI18n()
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
  if (q.isError || !q.data) return <div className="acc-empty"><h2>{t('Заказ не найден')}</h2><Link to="/account" className="btn btn-secondary">{t('К заказам')}</Link></div>
  const o = q.data

  return (
    <article className="acc-order">
      <Link to="/account" className="acc-link">{t('← Все заказы')}</Link>
      <h2>{t('Заказ №{n}', { n: o.number })} <span className="acc-badge">{t(statusLabel(o.status))}</span></h2>
      <p className="acc-sub">{o.createdAt ? dateTime(o.createdAt) : ''}</p>
      <dl className="acc-facts">
        <div><dt>{t('Получатель')}</dt><dd>{o.contactName}, {o.contactPhone}</dd></div>
        <div><dt>{t('Получение')}</dt><dd>{o.deliveryType === 'Courier' ? t('Курьер: {a}', { a: o.addressText ?? '' }) : t('Самовывоз')}</dd></div>
        <div><dt>{t('Оплата')}</dt><dd>{t(methodLabel(o.paymentMethod))} — {t(payStatusLabel(o.paymentStatus))}</dd></div>
        {o.deliveryCode && <div><dt>{t('Код вручения')}</dt><dd><strong>{o.deliveryCode}</strong> {t('— назовите его курьеру')}</dd></div>}
      </dl>
      <ul className="acc-lines" aria-label={t('Состав заказа')}>
        {o.items.map((i) => <li key={i.variantId + i.sku}><span>{i.name} × {i.quantity}</span><span>{money(i.lineTotal)}</span></li>)}
      </ul>
      <dl className="cart-total">
        <div><dt>{t('Товары')}</dt><dd>{money(o.subtotal)}</dd></div>
        {o.discount > 0 && <div><dt>{t('Скидка')}</dt><dd>−{money(o.discount)}</dd></div>}
        <div><dt>{t('Доставка')}</dt><dd>{o.deliveryPrice > 0 ? money(o.deliveryPrice) : t('бесплатно')}</dd></div>
        <div className="cart-total-main"><dt>{t('Итого')}</dt><dd>{money(o.total)}</dd></div>
      </dl>

      {err && <p role="alert" className="form-error">{err}</p>}
      <div className="acc-actions">
        {awaitingPayment(o) && <Button onClick={() => pay.mutate()} disabled={pay.isPending}>{t('Оплатить онлайн')}</Button>}
        {canCancel(o) && <Button variant="secondary" onClick={() => { if (window.confirm(t('Отменить заказ?'))) cancel.mutate() }} disabled={cancel.isPending}>{t('Отменить заказ')}</Button>}
        <Button variant="secondary" onClick={() => setReceiptOpen((v) => !v)} aria-expanded={receiptOpen}>{receiptOpen ? t('Скрыть квитанцию') : t('Квитанция')}</Button>
      </div>

      {receiptOpen && (
        <section className="acc-receipt" aria-label={t('Квитанция')}>
          {receipt.isPending && <Skeleton variant="form" />}
          {receipt.isError && <p role="alert" className="form-error">{messageOf(receipt.error)}</p>}
          {receipt.data && (
            <>
              <h3>{t('Квитанция')} {receipt.data.number}</h3>
              <p className="acc-sub">{t('Внутренний документ магазина, не фискальный чек')} · {dateTime(receipt.data.generatedAt)}</p>
              <ul className="acc-lines">
                {receipt.data.lines.map((l) => <li key={l.sku}><span>{l.name} × {l.quantity}</span><span>{money(l.lineTotal)}</span></li>)}
              </ul>
              <dl className="cart-total">
                <div><dt>{t('Товары')}</dt><dd>{money(receipt.data.subtotal)}</dd></div>
                {receipt.data.promoDiscount > 0 && <div><dt>{t('Промокод')}</dt><dd>−{money(receipt.data.promoDiscount)}</dd></div>}
                {receipt.data.bonusDiscount > 0 && <div><dt>{t('Бонусы')}</dt><dd>−{money(receipt.data.bonusDiscount)}</dd></div>}
                <div><dt>{t('Доставка')}</dt><dd>{money(receipt.data.deliveryPrice)}</dd></div>
                <div className="cart-total-main"><dt>{t('Итого')}</dt><dd>{money(receipt.data.total)}</dd></div>
                <div><dt>{t('Оплачено')}</dt><dd>{money(receipt.data.paidAmount)}</dd></div>
                {receipt.data.refundedAmount > 0 && <div><dt>{t('Возвращено')}</dt><dd>{money(receipt.data.refundedAmount)}</dd></div>}
              </dl>
              <Button variant="secondary" onClick={() => window.print()}>{t('Распечатать')}</Button>
            </>
          )}
        </section>
      )}

      <OrderExtras key={o.id} order={o} />

      {o.history && o.history.length > 0 && (
        <section aria-label={t('История статусов')}>
          <h3>{t('История')}</h3>
          <ol className="acc-history">
            {o.history.map((h, i) => <li key={i}><span>{t(statusLabel(h.status))}</span><span className="acc-sub">{dateTime(h.createdAt)}</span></li>)}
          </ol>
        </section>
      )}
    </article>
  )
}
