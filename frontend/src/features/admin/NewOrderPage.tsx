import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { Empty } from '@/shared/ui/Empty'
import { money } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { adminApi, type OrderVariant } from './adminApi'
import { Choice, FormError, Textarea } from './ui'

/** Заказ по телефону: оператор набирает товары и данные клиента. Оплата только при получении. */
export function NewOrderPage() {
  const { t } = useI18n()
  const { can } = useAuth()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const [name, setName] = useState('')
  const [phone, setPhone] = useState('+992')
  const [deliveryType, setDeliveryType] = useState('Courier')
  const [zoneId, setZoneId] = useState('')
  const [address, setAddress] = useState('')
  const [payment, setPayment] = useState('CashOnDelivery')
  const [comment, setComment] = useState('')
  const [lines, setLines] = useState<{ v: OrderVariant; quantity: number }[]>([])
  const [text, setText] = useState('')
  const [term, setTerm] = useState('')
  const [err, setErr] = useState('')

  const allowed = can('orders.edit')
  const courier = deliveryType === 'Courier'
  const zones = useQuery({ queryKey: ['adm-order-zones'], queryFn: adminApi.orderZones, enabled: allowed, retry: false })
  const found = useQuery({ queryKey: ['adm-order-products', term], queryFn: () => adminApi.orderProducts(term), enabled: allowed && term.length >= 2, retry: false })

  const zone = zones.data?.find((z) => z.id === zoneId)
  const subtotal = lines.reduce((s, l) => s + l.v.price * l.quantity, 0)
  const delivery = !courier || !zone || (zone.freeFrom != null && subtotal >= zone.freeFrom) ? 0 : zone.price

  const create = useMutation({
    mutationFn: () => adminApi.createOrder({
      contactName: name.trim(), contactPhone: phone.trim(), deliveryType, paymentMethod: payment,
      addressText: courier ? address.trim() : null, zoneId: courier && zoneId ? zoneId : null, comment: comment.trim() || null,
      items: lines.map((l) => ({ variantId: l.v.variantId, quantity: l.quantity })),
    }),
    onSuccess: (o) => { void qc.invalidateQueries({ queryKey: ['adm-orders'] }); navigate(`/admin/orders/${o.id}`) },
    onError: (e) => setErr(messageOf(e)),
  })

  if (!allowed) return <p role="alert" className="form-error">{t('Нет права на оформление заказов.')}</p>

  const add = (v: OrderVariant) => setLines((old) => (old.some((l) => l.v.variantId === v.variantId) ? old : [...old, { v, quantity: 1 }]))
  const setQty = (id: string, quantity: number) => setLines((old) => old.map((l) => (l.v.variantId === id ? { ...l, quantity } : l)))
  const submit = (e: FormEvent) => {
    e.preventDefault()
    setErr('')
    if (lines.length === 0) { setErr(t('Добавьте хотя бы один товар.')); return }
    create.mutate()
  }

  return (
    <article className="adm-detail">
      <Link to="/admin/orders" className="acc-link">{t('← Все заказы')}</Link>
      <h1>{t('Заказ по телефону')}</h1>
      <form onSubmit={submit} className="adm-two">
        <section className="adm-panel">
          <h2>{t('Товары')}</h2>
          <div className="adm-inline adm-pick-search">
            <input aria-label={t('Найти товар')} placeholder={t('Название или артикул')} value={text} onChange={(e) => setText(e.target.value)}
              onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); setTerm(text.trim()) } }} />
            <Button variant="secondary" onClick={() => setTerm(text.trim())}>{t('Найти')}</Button>
          </div>
          {found.isError && <p role="alert" className="form-error">{messageOf(found.error)}</p>}
          {found.data && (found.data.length === 0 ? <Empty icon="box">{t('Ничего не найдено.')}</Empty> : (
            <ul className="adm-rows" aria-label={t('Найденные товары')}>
              {found.data.map((v) => (
                <li key={v.variantId}>
                  <span>{v.name}<div className="adm-muted">{money(v.price)} · {t('в наличии {n}', { n: v.available })}</div></span>
                  <button type="button" className="adm-linkbtn" disabled={v.available < 1 || lines.some((l) => l.v.variantId === v.variantId)}
                    aria-label={`${t('Добавить')}: ${v.name}`} onClick={() => add(v)}>{t('Добавить')}</button>
                </li>
              ))}
            </ul>
          ))}
          <h2>{t('Состав')}</h2>
          {lines.length === 0 && <p className="adm-muted">{t('Товары не выбраны.')}</p>}
          <ul className="adm-rows" aria-label={t('Состав заказа')}>
            {lines.map((l) => (
              <li key={l.v.variantId}>
                <span>{l.v.name}<div className="adm-muted">{money(l.v.price * l.quantity)}</div></span>
                <span className="adm-inline">
                  <input type="number" min={1} max={Math.min(100, l.v.available)} value={l.quantity} aria-label={`${t('Количество')}: ${l.v.name}`}
                    onChange={(e) => setQty(l.v.variantId, Math.max(1, Math.floor(Number(e.target.value) || 1)))} />
                  <button type="button" className="adm-linkbtn" aria-label={`${t('Убрать')}: ${l.v.name}`}
                    onClick={() => setLines((old) => old.filter((x) => x !== l))}>{t('Убрать')}</button>
                </span>
              </li>
            ))}
          </ul>
          <dl className="cart-total">
            <div><dt>{t('Товары')}</dt><dd>{money(subtotal)}</dd></div>
            {courier && <div><dt>{t('Доставка')}</dt><dd>{zone ? money(delivery) : '—'}</dd></div>}
            <div className="cart-total-main"><dt>{t('Итого')}</dt><dd>{money(subtotal + delivery)}</dd></div>
          </dl>
        </section>
        <section className="adm-panel">
          <h2>{t('Получатель')}</h2>
          <Input label={t('Имя')} required value={name} onChange={(e) => setName(e.target.value)} />
          <Input label={t('Телефон')} required type="tel" value={phone} onChange={(e) => setPhone(e.target.value)} />
          <Choice label={t('Получение')} value={deliveryType} onChange={setDeliveryType}>
            <option value="Courier">{t('Курьер')}</option>
            <option value="Pickup">{t('Самовывоз')}</option>
          </Choice>
          {courier && (
            <>
              <Choice label={t('Зона доставки')} value={zoneId} onChange={setZoneId}>
                <option value="">{t('Определить по адресу')}</option>
                {(zones.data ?? []).map((z) => <option key={z.id} value={z.id}>{z.name} — {money(z.price)}</option>)}
              </Choice>
              <Input label={t('Адрес')} required value={address} onChange={(e) => setAddress(e.target.value)} />
            </>
          )}
          <Choice label={t('Оплата')} value={payment} onChange={setPayment}>
            <option value="CashOnDelivery">{t('Наличными при получении')}</option>
            <option value="CardOnDelivery">{t('Картой при получении')}</option>
          </Choice>
          <Textarea label={t('Комментарий')} value={comment} onChange={(e) => setComment(e.target.value)} />
          <FormError text={err} />
          <Button type="submit" disabled={create.isPending}>{t('Создать заказ')}</Button>
        </section>
      </form>
    </article>
  )
}
