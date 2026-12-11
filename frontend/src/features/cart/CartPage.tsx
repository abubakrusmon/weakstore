import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { money, plural } from '@/shared/lib/format'
import { cartApi, type Cart, type CartItem } from './cartApi'
import { useCart } from './useCart'
import { Skeleton } from '@/shared/ui/Skeleton'
import './cart.css'
import { useI18n } from '@/shared/i18n/I18n'

export function CartPage() {
  const { t } = useI18n()
  const { user } = useAuth()
  const nav = useNavigate()
  const { cart, isPending, isError, set, refetch } = useCart()
  const [error, setError] = useState('')
  const [removed, setRemoved] = useState<{ variantId: string; quantity: number; name: string } | null>(null)
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)
  useEffect(() => () => clearTimeout(timer.current), [])

  const run = async (fn: () => Promise<Cart>) => {
    setError('')
    try { set(await fn()) } catch (e) { setError(messageOf(e)) }
  }

  const remove = async (item: CartItem) => {
    await run(() => cartApi.remove(item.variantId))
    setRemoved({ variantId: item.variantId, quantity: item.quantity, name: item.productName })
    clearTimeout(timer.current)
    timer.current = setTimeout(() => setRemoved(null), 5000)
  }
  const undo = async () => {
    if (!removed) return
    const r = removed
    setRemoved(null)
    await run(() => cartApi.add(r.variantId, r.quantity))
  }

  if (isPending) return <section className="container cart-state"><Skeleton variant="list" /></section>
  if (isError || !cart) {
    return (
      <section className="container cart-state">
        <h1>{t('Не удалось загрузить корзину')}</h1>
        <Button onClick={() => void refetch()}>{t('Повторить')}</Button>
      </section>
    )
  }

  if (cart.items.length === 0) {
    return (
      <section className="container cart-state">
        <h1>{t('Корзина пуста')}</h1>
        <p>{t('Загляните в каталог — там много интересного.')}</p>
        <Link to="/catalog" className="btn btn-primary">{t('Перейти в каталог')}</Link>
        {removed && <UndoBar name={removed.name} onUndo={() => void undo()} />}
      </section>
    )
  }

  const selected = cart.items.filter((i) => i.isSelected)
  const blocked = selected.some((i) => i.warning)
  const canOrder = selected.length > 0 && !blocked

  return (
    <section className="container cart">
      <h1>{t('Корзина')} <span className="cart-n">{plural(cart.items.length, t('позиция'), t('позиции'), t('позиций'))}</span></h1>
      {error && <p role="alert" className="form-error">{error}</p>}
      {removed && <UndoBar name={removed.name} onUndo={() => void undo()} />}

      <div className="cart-grid">
        <ul className="cart-list" aria-label={t('Товары в корзине')}>
          {cart.items.map((i) => (
            <li key={i.variantId} className="cart-row">
              <input type="checkbox" checked={i.isSelected} aria-label={t('Выбрать {n}', { n: i.productName })}
                onChange={(e) => void run(() => cartApi.select(i.variantId, e.target.checked))} />
              <div className="cart-img">{i.image ? <img src={i.image} alt="" /> : <span aria-hidden="true">{i.productName.slice(0, 1)}</span>}</div>
              <div className="cart-info">
                <strong>{i.productName}</strong>
                <span className="cart-var">{i.variantName}</span>
                {i.promotionName && <span className="cart-promo">{t('Акция: {n}', { n: i.promotionName })}</span>}
                {i.warning && <span role="alert" className="cart-warn">{i.warning}</span>}
                <div className="cart-actions">
                  {user?.type === 'Customer' && <button type="button" onClick={() => void run(() => cartApi.toFavorites(i.variantId))}>{t('В избранное')}</button>}
                  <button type="button" onClick={() => void remove(i)}>{t('Удалить')}</button>
                </div>
              </div>
              <div className="cart-qty" role="group" aria-label={t('Количество: {n}', { n: i.productName })}>
                <button type="button" aria-label={t('Уменьшить')} onClick={() => void run(() => cartApi.setQuantity(i.variantId, i.quantity - 1))}>−</button>
                <output aria-label={t('Количество')}>{i.quantity}</output>
                <button type="button" aria-label={t('Увеличить')} disabled={i.quantity >= i.available}
                  onClick={() => void run(() => cartApi.setQuantity(i.variantId, i.quantity + 1))}>+</button>
              </div>
              <div className="cart-sum">
                <strong>{money(i.lineTotal)}</strong>
                {i.oldPrice && i.oldPrice > i.price && <s>{money(i.oldPrice * i.quantity)}</s>}
              </div>
            </li>
          ))}
        </ul>

        <aside className="cart-aside" aria-label={t('Итого')}>
          <PromoBox cart={cart} run={run} />
          {user?.type === 'Customer' && <BonusBox cart={cart} run={run} />}
          <dl className="cart-total">
            <div><dt>{t('Товары ({n})', { n: selected.length })}</dt><dd>{money(cart.subtotal)}</dd></div>
            {cart.discount > 0 && <div><dt>{t('Промокод')}</dt><dd>−{money(cart.discount)}</dd></div>}
            {!!cart.bonusApplied && <div><dt>{t('Баллы')}</dt><dd>−{money(cart.bonusApplied)}</dd></div>}
            {cart.freeDelivery && <div><dt>{t('Доставка')}</dt><dd>{t('бесплатно')}</dd></div>}
            <div className="cart-total-main"><dt>{t('Итого')}</dt><dd>{money(cart.total)}</dd></div>
          </dl>
          <p className="cart-hint">{t('Стоимость доставки рассчитаем при оформлении.')}</p>
          {!!cart.bonusWillEarn && <p className="cart-hint">{t('За этот заказ начислим')} {plural(cart.bonusWillEarn, t('балл'), t('балла'), t('баллов'))}.</p>}
          {blocked && <p role="alert" className="cart-warn">{t('Уберите недоступные товары или снимите с них галочку.')}</p>}
          <Button full disabled={!canOrder} onClick={() => nav('/checkout')}>{t('Оформить заказ')}</Button>
        </aside>
      </div>
    </section>
  )
}

function UndoBar({ name, onUndo }: { name: string; onUndo: () => void }) {
  const { t } = useI18n()
  return (
    <p className="cart-undo" role="status">
      {t('«{name}» удалён из корзины.', { name })} <button type="button" onClick={onUndo}>{t('Отменить')}</button>
    </p>
  )
}

type Runner = (fn: () => Promise<Cart>) => Promise<void>

function PromoBox({ cart, run }: { cart: Cart; run: Runner }) {
  const { t } = useI18n()
  const [code, setCode] = useState('')
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!code.trim()) return
    await run(() => cartApi.applyPromo(code.trim()))
    setCode('')
  }
  if (cart.promoCode) {
    return (
      <div className="cart-box">
        <p>{t('Промокод')} <strong>{cart.promoCode}</strong></p>
        {cart.promoError && <p role="alert" className="cart-warn">{cart.promoError}</p>}
        <button type="button" onClick={() => void run(() => cartApi.removePromo())}>{t('Убрать промокод')}</button>
      </div>
    )
  }
  return (
    <form className="cart-box" onSubmit={(e) => void submit(e)}>
      <label htmlFor="promo">{t('Промокод')}</label>
      <div className="cart-inline">
        <input id="promo" value={code} onChange={(e) => setCode(e.target.value)} autoComplete="off" />
        <Button type="submit" variant="secondary">{t('Применить')}</Button>
      </div>
    </form>
  )
}

function BonusBox({ cart, run }: { cart: Cart; run: Runner }) {
  const { t } = useI18n()
  const balance = cart.bonusBalance ?? 0
  const max = cart.bonusMax ?? 0
  const [value, setValue] = useState('')
  if (balance <= 0) return null
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    await run(() => cartApi.setBonus(Math.max(0, Math.floor(Number(value) || 0))))
    setValue('')
  }
  return (
    <form className="cart-box" onSubmit={(e) => void submit(e)}>
      <label htmlFor="bonus">{t('Списать баллы')}</label>
      <p className="cart-hint">{t('На счёте {b}, можно списать до {m}.', { b: balance, m: max })}</p>
      <div className="cart-inline">
        <input id="bonus" type="number" min={0} max={max} value={value} onChange={(e) => setValue(e.target.value)} />
        <Button type="submit" variant="secondary">{t('Списать')}</Button>
      </div>
      {!!cart.bonusApplied && <button type="button" onClick={() => void run(() => cartApi.setBonus(0))}>{t('Не списывать ({n})', { n: cart.bonusApplied })}</button>}
    </form>
  )
}
