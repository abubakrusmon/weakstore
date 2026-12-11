import { useState } from 'react'
import { Link, useLocation, useParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { money } from '@/shared/lib/format'
import { awaitingPayment, cartApi, methodLabel, payStatusLabel, statusLabel } from './cartApi'
import { Skeleton } from '@/shared/ui/Skeleton'
import './cart.css'
import { useI18n } from '@/shared/i18n/I18n'

export function OrderDonePage() {
  const { t } = useI18n()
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
        <h1>{t('Заказ не найден')}</h1>
        <Link to="/catalog" className="btn btn-primary">{t('В каталог')}</Link>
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
      <h1>{t('Спасибо за заказ №{n}', { n: o.number })}</h1>
      <p role="status">{t('Мы приняли заказ и скоро свяжемся с вами. Статус можно смотреть в личном кабинете.')}</p>
      <p className="co-note">{t('Статус')}: {t(statusLabel(o.status))} · {t('Оплата')}: {t(methodLabel(o.paymentMethod))} ({t(payStatusLabel(o.paymentStatus))})</p>
      {awaitingPayment(o) && (
        <div className="co-code">
          {payError && <p role="alert" className="form-error">{t('Не удалось создать платёж: {e}. Заказ сохранён, оплатить можно позже.', { e: payError })}</p>}
          <Button onClick={() => void pay()} disabled={busy}>{busy ? t('Открываем оплату…') : t('Оплатить онлайн')}</Button>
        </div>
      )}
      <ul aria-label={t('Состав заказа')}>
        {o.items.map((i) => <li key={i.variantId + i.sku}><span>{i.name} × {i.quantity}</span><span>{money(i.lineTotal)}</span></li>)}
      </ul>
      <dl className="cart-total">
        <div><dt>{t('Товары')}</dt><dd>{money(o.subtotal)}</dd></div>
        {o.discount > 0 && <div><dt>{t('Скидка')}</dt><dd>−{money(o.discount)}</dd></div>}
        <div><dt>{t('Доставка')}</dt><dd>{o.deliveryPrice > 0 ? money(o.deliveryPrice) : t('бесплатно')}</dd></div>
        <div className="cart-total-main"><dt>{t('Итого')}</dt><dd>{money(o.total)}</dd></div>
      </dl>
      <div className="done-actions">
        <Link to="/catalog" className="btn btn-primary">{t('Продолжить покупки')}</Link>
        <Link to={`/account/orders/${o.id}`} className="btn btn-secondary">{t('Заказ в кабинете')}</Link>
      </div>
    </section>
  )
}
