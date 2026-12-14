import { Select } from '@/shared/ui/Select'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ApiError } from '@/shared/api/client'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { isTjDigits, tjPhone } from '@/features/auth/roles'
import { Button } from '@/shared/ui/Button'
import { CodeInput } from '@/shared/ui/CodeInput'
import { Input } from '@/shared/ui/Input'
import { PhoneInput } from '@/shared/ui/PhoneInput'
import { money } from '@/shared/lib/format'
import { cartApi, slotLabel, type CheckoutInput, type DeliveryType, type PaymentMethod } from './cartApi'
import { useCart } from './useCart'
import { Skeleton } from '@/shared/ui/Skeleton'
import { useStore } from '@/shared/config/useStore'
import './cart.css'
import { useI18n } from '@/shared/i18n/I18n'

const payments: { value: PaymentMethod; label: string }[] = [
  { value: 'Online', label: 'Онлайн картой' },
  { value: 'CardOnDelivery', label: 'Картой курьеру' },
  { value: 'CashOnDelivery', label: 'Наличными курьеру' },
]

/** Заказы дороже этой суммы с оплатой курьеру подтверждаются кодом из SMS (порог задаёт сервер, по умолчанию 5000). */
const HIGH_VALUE = 5000

const digitsOf = (phone?: string | null) => (phone ?? '').replace(/\D/g, '').replace(/^992/, '').slice(0, 9)
const newKey = () => (crypto.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random().toString(16).slice(2)}`)

export function CheckoutPage() {
  const { t } = useI18n()
  const shop = useStore()
  const { user } = useAuth()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { cart, isPending } = useCart()

  const [name, setName] = useState(user?.name ?? '')
  const [phone, setPhone] = useState(digitsOf(user?.phone))
  const [delivery, setDelivery] = useState<DeliveryType>('Courier')
  const [address, setAddress] = useState('')
  const [addressId, setAddressId] = useState<string | null>(null)
  const [slotId, setSlotId] = useState('')
  const [payment, setPayment] = useState<PaymentMethod>('Online')
  const [comment, setComment] = useState('')
  const [consent, setConsent] = useState(false)
  const [code, setCode] = useState('')
  const [codeAsked, setCodeAsked] = useState(false)
  const [needCode, setNeedCode] = useState(false)
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [formError, setFormError] = useState('')
  const [busy, setBusy] = useState(false)
  const key = useRef<{ sig: string; id: string } | null>(null)

  const courier = delivery === 'Courier'
  const slots = useQuery({ queryKey: ['slots'], queryFn: cartApi.slots, enabled: courier, retry: false })
  const saved = useQuery({ queryKey: ['addresses'], queryFn: cartApi.addresses, enabled: courier, retry: false })
  const check = useQuery({
    queryKey: ['delivery-check', address.trim()], queryFn: () => cartApi.deliveryCheck(address.trim()),
    enabled: courier && address.trim().length >= 5, retry: false,
  })

  // Подставляем адрес по умолчанию, пока пользователь ничего не вводил.
  useEffect(() => {
    const def = saved.data?.find((a) => a.isDefault) ?? saved.data?.[0]
    if (def && !address) { setAddress(def.text); setAddressId(def.id) }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [saved.data])

  if (isPending) return <section className="container checkout"><Skeleton variant="form" /></section>
  const selected = cart?.items.filter((i) => i.isSelected) ?? []
  if (!cart || selected.length === 0) {
    return (
      <section className="container checkout">
        <h1>{t('Оформление заказа')}</h1>
        <p>{t('В корзине нет выбранных товаров.')}</p>
        <Link to="/cart" className="btn btn-primary">{t('Вернуться в корзину')}</Link>
      </section>
    )
  }

  const chosenSlot = slots.data?.find((s) => s.id === slotId)
  const delPrice = courier && check.data ? check.data.price : 0
  const grand = cart.total + delPrice
  const codeRequired = needCode || (payment !== 'Online' && grand > HIGH_VALUE)
  const zoneError = check.isError ? messageOf(check.error) : ''

  const sendCode = async () => {
    setFormError('')
    if (!isTjDigits(phone)) { setErrors((e) => ({ ...e, phone: t('Укажите 9 цифр номера') })); return }
    try { await cartApi.sendPhoneCode(tjPhone(phone)); setCodeAsked(true) } catch (err) { setFormError(messageOf(err)) }
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    const er: Record<string, string> = {}
    if (!name.trim()) er.name = t('Укажите имя получателя')
    if (!isTjDigits(phone)) er.phone = t('Укажите 9 цифр номера')
    if (courier && !address.trim()) er.address = t('Укажите адрес доставки')
    if (codeRequired && code.length !== 6) er.code = t('Введите 6 цифр из SMS')
    if (!consent) er.consent = t('Нужно согласие с офертой и обработкой данных')
    setErrors(er); setFormError('')
    if (Object.keys(er).length > 0) return

    const input: CheckoutInput = {
      deliveryType: delivery, paymentMethod: payment, contactName: name.trim(), contactPhone: tjPhone(phone),
      addressText: courier && !addressId ? address.trim() : null, addressId: courier ? addressId : null, lat: null, lng: null,
      comment: comment.trim() || null, slotId: courier && slotId ? slotId : null, zoneId: chosenSlot?.zoneId ?? check.data?.zoneId ?? null,
      phoneCode: codeRequired ? code : null,
    }
    // Тот же запрос — тот же ключ (повтор после сбоя не создаст второй заказ); другие данные — новый ключ.
    const sig = JSON.stringify(input)
    if (key.current?.sig !== sig) key.current = { sig, id: newKey() }

    setBusy(true)
    try {
      const res = await cartApi.checkout(input, key.current.id)
      await qc.invalidateQueries({ queryKey: ['cart'] })
      if (res.paymentUrl) window.location.assign(res.paymentUrl)
      else nav(`/order/${res.order.id}/done`, { replace: true, state: { paymentError: res.paymentError ?? null } })
    } catch (err) {
      if (err instanceof ApiError && err.code === 'phone_verification_required') { setNeedCode(true); setFormError(t('Для заказа на такую сумму подтвердите номер кодом из SMS.')) }
      else setFormError(messageOf(err))
    } finally { setBusy(false) }
  }

  return (
    <section className="container checkout">
      <h1>{t('Оформление заказа')}</h1>
      <div className="checkout-grid">
        <form onSubmit={(e) => void submit(e)} noValidate>
          <fieldset className="co-block">
            <legend>{t('Контакты')}</legend>
            <Input label={t('Имя')} value={name} onChange={(e) => setName(e.target.value)} error={errors.name} autoComplete="name" />
            <PhoneInput label={t('Телефон получателя')} value={phone} onChange={setPhone} error={errors.phone} />
          </fieldset>

          <fieldset className="co-block">
            <legend>{t('Получение')}</legend>
            <label className="co-choice"><input type="radio" name="delivery" checked={courier} onChange={() => setDelivery('Courier')} /> {t('Курьером')}</label>
            <label className="co-choice"><input type="radio" name="delivery" checked={!courier} onChange={() => setDelivery('Pickup')} /> {t('Самовывоз')}</label>
            {courier ? (
              <>
                {saved.data && saved.data.length > 1 && (
                  <Select className="co-select" aria-label={t('Сохранённые адреса')} value={addressId ?? ''}
                    onChange={(e) => { const a = saved.data?.find((x) => x.id === e.target.value); if (a) { setAddress(a.text); setAddressId(a.id) } }}>
                    <option value="">{t('Выбрать сохранённый адрес')}</option>
                    {saved.data.map((a) => <option key={a.id} value={a.id}>{a.text}</option>)}
                  </Select>
                )}
                <Input label={t('Адрес доставки')} value={address} onChange={(e) => { setAddress(e.target.value); setAddressId(null) }} error={errors.address} autoComplete="street-address" />
                {check.data && <p className="co-note" role="status">{t('Зона')}: {check.data.zoneName}. {t('Доставка')}: {check.data.price > 0 ? money(check.data.price) : t('бесплатно')}.{check.data.freeFrom ? ' ' + t('Бесплатно от {m}.', { m: money(check.data.freeFrom) }) : ''}</p>}
                {zoneError && <p className="form-error" role="alert">{zoneError}</p>}
                <div className="field">
                  <label htmlFor="slot">{t('Время доставки')}</label>
                  <Select id="slot" className="co-select" value={slotId} onChange={(e) => setSlotId(e.target.value)}>
                    <option value="">{t('Как можно скорее')}</option>
                    {(slots.data ?? []).map((s) => <option key={s.id} value={s.id}>{slotLabel(s)}</option>)}
                  </Select>
                </div>
              </>
            ) : <p className="co-note">{shop.address ? t('Заберите заказ в магазине: {address}. Мы позвоним, когда он будет готов.', { address: shop.address }) : t('Заберите заказ в магазине. Мы позвоним, когда он будет готов.')}</p>}
          </fieldset>

          <fieldset className="co-block">
            <legend>{t('Оплата')}</legend>
            {payments.map((p) => (
              <label key={p.value} className="co-choice">
                <input type="radio" name="payment" checked={payment === p.value} onChange={() => setPayment(p.value)} /> {t(p.label)}
              </label>
            ))}
            {payment === 'Online' && <p className="co-note">{t('Сумма блокируется на карте и списывается только при вручении заказа.')}</p>}
            {codeRequired && (
              <div className="co-code">
                <p className="co-note">{t('Заказ на большую сумму с оплатой курьеру нужно подтвердить: мы отправим код на +992 {p}.', { p: phone || '…' })}</p>
                <Button variant="secondary" onClick={() => void sendCode()}>{codeAsked ? t('Отправить код ещё раз') : t('Получить код')}</Button>
                <CodeInput label={t('Код из SMS')} value={code} onChange={setCode} />
                {errors.code && <span role="alert" className="field-error">{errors.code}</span>}
              </div>
            )}
          </fieldset>

          <fieldset className="co-block">
            <legend>{t('Комментарий')}</legend>
            <Input label={t('Комментарий курьеру или магазину')} value={comment} onChange={(e) => setComment(e.target.value)} maxLength={500} />
          </fieldset>

          <div>
            <label className="co-choice">
              <input type="checkbox" checked={consent} onChange={(e) => setConsent(e.target.checked)} />
              {t('Согласен с офертой и политикой обработки персональных данных')}
            </label>
            {errors.consent && <span role="alert" className="field-error">{errors.consent}</span>}
          </div>
          {formError && <p role="alert" className="form-error">{formError}</p>}
          <Button type="submit" disabled={busy}>{busy ? t('Оформляем…') : t('Оформить заказ')}</Button>
        </form>

        <aside className="cart-aside" aria-label={t('Ваш заказ')}>
          <h2>{t('Ваш заказ')}</h2>
          <ul className="done">
            {selected.map((i) => <li key={i.variantId}><span>{i.productName} × {i.quantity}</span><span>{money(i.lineTotal)}</span></li>)}
          </ul>
          <dl className="cart-total">
            <div><dt>{t('Товары')}</dt><dd>{money(cart.subtotal)}</dd></div>
            {cart.discount > 0 && <div><dt>{t('Промокод')}</dt><dd>−{money(cart.discount)}</dd></div>}
            {!!cart.bonusApplied && <div><dt>{t('Бонусы')}</dt><dd>−{money(cart.bonusApplied)}</dd></div>}
            {courier && check.data && <div><dt>{t('Доставка')}</dt><dd>{delPrice > 0 ? money(delPrice) : t('бесплатно')}</dd></div>}
            <div className="cart-total-main"><dt>{t('Итого')}</dt><dd>{money(grand)}</dd></div>
          </dl>
          {courier && !check.data && <p className="cart-hint">{t('Стоимость доставки появится после ввода адреса.')}</p>}
        </aside>
      </div>
    </section>
  )
}
