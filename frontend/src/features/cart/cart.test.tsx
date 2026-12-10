import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'
import { tokenStore } from '@/shared/api/client'
import { slotLabel, type Cart } from './cartApi'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const item = (over = {}) => ({
  variantId: 'v1', productId: 'p1', productName: 'WeakPhone X', variantName: '128 ГБ', sku: 'S1', image: null,
  price: 30000, oldPrice: null, quantity: 1, isSelected: true, available: 5, lineTotal: 30000, warning: null, ...over,
})
const makeCart = (over: Partial<Cart> = {}): Cart => ({
  cartId: 'c1', guestToken: null, items: [item()], subtotal: 30000, promoCode: null, discount: 0, promoError: null, total: 30000,
  bonusBalance: 0, bonusApplied: 0, bonusMax: 0, bonusWillEarn: 1500, ...over,
})

const customer = { id: 'u1', name: 'Али', email: null, phone: '+992900112233', type: 'Customer', mustChangePassword: false, twoFactorEnabled: false }

let cart: Cart
let calls: { method: string; url: string; body?: any; key?: string | null }[] = [] // eslint-disable-line @typescript-eslint/no-explicit-any
let loggedIn = false

beforeEach(() => {
  cart = makeCart(); calls = []; loggedIn = true
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input).replace('/api', '')
    const method = (init?.method ?? 'GET').toUpperCase()
    const body = init?.body ? JSON.parse(String(init.body)) : undefined
    calls.push({ method, url, body, key: new Headers(init?.headers).get('Idempotency-Key') })

    if (url === '/auth/refresh') return loggedIn ? json({ accessToken: 't' }) : json({}, 401)
    if (url === '/auth/me') return json({ user: customer, permissions: [] })
    if (url === '/store/cart/' && method === 'GET') return json(cart)
    if (url.startsWith('/store/cart/items/') && method === 'PATCH') {
      cart = { ...cart, items: [item({ quantity: body.quantity, lineTotal: 30000 * body.quantity })] }
      return json(cart)
    }
    if (url.startsWith('/store/cart/items/') && method === 'DELETE') { cart = makeCart({ items: [], subtotal: 0, total: 0 }); return json(cart) }
    if (url === '/store/cart/items' && method === 'POST') { cart = makeCart(); return json(cart) }
    if (url === '/store/cart/promo' && method === 'PUT') {
      cart = makeCart({ promoCode: body.code, promoError: 'Срок действия промокода истёк.' }); return json(cart)
    }
    if (url === '/store/cart/bonus') { cart = { ...cart, bonusApplied: body.amount, total: 30000 - body.amount }; return json(cart) }
    if (url === '/store/delivery/slots') return json([{ id: 's1', zoneId: 'z1', date: '2026-12-10', from: '10:00:00', to: '12:00:00', freePlaces: 3 }])
    if (url.startsWith('/store/delivery/check')) return json({ zoneId: 'z1', zoneName: 'Душанбе', price: 300, freeFrom: null, minOrderAmount: null, currency: 'TJS' })
    if (url === '/store/orders/phone-code') return json({ resendAfterSeconds: 60, expiresInSeconds: 300 })
    if (url === '/account/addresses') return json([{ id: 'a1', text: 'Душанбе, Рудаки 1', lat: null, lng: null, isDefault: true }])
    if (url === '/store/orders' && method === 'POST') {
      return json({ order: { id: 'o1', number: 1001, status: 'Confirmed', deliveryType: body.deliveryType, paymentMethod: body.paymentMethod, paymentStatus: 'Pending',
        contactName: body.contactName, contactPhone: body.contactPhone, addressText: body.addressText, subtotal: 30000, discount: 0, deliveryPrice: 300, total: 30300, items: [] }, paymentUrl: null })
    }
    if (url === '/store/orders/o1') {
      return json({ id: 'o1', number: 1001, status: 'Confirmed', deliveryType: 'Courier', paymentMethod: 'CashOnDelivery', paymentStatus: 'Pending',
        contactName: 'Али', contactPhone: '+992900112233', addressText: 'Душанбе, Рудаки 1', subtotal: 30000, discount: 0, deliveryPrice: 300, total: 30300,
        items: [{ variantId: 'v1', sku: 'S1', name: 'WeakPhone X — 128 ГБ', unitPrice: 30000, quantity: 1, lineTotal: 30000 }] })
    }
    return json({}, 404)
  })
})
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const Tree = () => useRoutes(routes)
const open = (path: string) => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)

describe('корзина', () => {
  it('пустая корзина предлагает перейти в каталог', async () => {
    cart = makeCart({ items: [], subtotal: 0, total: 0 })
    open('/cart')
    expect(await screen.findByRole('heading', { name: 'Корзина пуста' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Перейти в каталог' })).toBeInTheDocument()
  })

  it('показывает позиции и меняет количество', async () => {
    open('/cart')
    expect(await screen.findByText('WeakPhone X')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Увеличить' }))
    await waitFor(() => expect(calls.find((c) => c.method === 'PATCH')?.body).toEqual({ quantity: 2 }))
    expect(await screen.findByText(/60\s?000/)).toBeInTheDocument()
  })

  it('удаляет позицию и позволяет отменить удаление', async () => {
    open('/cart')
    await userEvent.click(await screen.findByRole('button', { name: 'Удалить' }))
    expect(await screen.findByRole('heading', { name: 'Корзина пуста' })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Отменить' }))
    expect(await screen.findByText('WeakPhone X')).toBeInTheDocument()
    expect(calls.find((c) => c.method === 'POST' && c.url === '/store/cart/items')?.body).toEqual({ variantId: 'v1', quantity: 1 })
  })

  it('показывает причину отказа промокода', async () => {
    open('/cart')
    await userEvent.type(await screen.findByLabelText('Промокод'), 'old')
    await userEvent.click(screen.getByRole('button', { name: 'Применить' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('истёк')
  })

  it('блокирует оформление при недоступном товаре', async () => {
    cart = makeCart({ items: [item({ warning: 'Нет в наличии.' })] })
    open('/cart')
    expect(await screen.findByText('Нет в наличии.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Оформить заказ' })).toBeDisabled()
  })

  it('счётчик на иконке корзины в шапке', async () => {
    cart = makeCart({ items: [item({ quantity: 3 })] })
    open('/cart')
    expect(await screen.findByRole('link', { name: 'Корзина, товаров: 3' })).toBeInTheDocument()
  })
})

describe('оформление', () => {
  beforeEach(() => { loggedIn = true })

  it('гостя отправляет на вход', async () => {
    loggedIn = false
    open('/checkout')
    expect(await screen.findByRole('heading', { name: 'Вход' })).toBeInTheDocument()
  })

  it('требует согласие и адрес', async () => {
    open('/checkout')
    await screen.findByDisplayValue('Душанбе, Рудаки 1')
    await userEvent.clear(screen.getByLabelText('Адрес доставки'))
    await userEvent.click(screen.getByRole('button', { name: 'Оформить заказ' }))
    expect(await screen.findByText('Укажите адрес доставки')).toBeInTheDocument()
    expect(screen.getByText(/Нужно согласие/)).toBeInTheDocument()
    expect(calls.some((c) => c.url === '/store/orders')).toBe(false)
  })

  it('оформляет заказ курьером и показывает страницу благодарности', async () => {
    open('/checkout')
    expect(await screen.findByDisplayValue('Душанбе, Рудаки 1')).toBeInTheDocument() // адрес по умолчанию
    expect(screen.getByLabelText('Телефон получателя')).toHaveValue('90 011 22 33')
    await userEvent.click(screen.getByLabelText('Время доставки'))
    await userEvent.click(await screen.findByRole('option', { name: /.+/ , selected: false }))
    await userEvent.click(screen.getByLabelText(/Согласен с офертой/))
    await userEvent.click(screen.getByRole('button', { name: 'Оформить заказ' }))

    expect(await screen.findByRole('heading', { name: 'Спасибо за заказ №1001' })).toBeInTheDocument()
    const sent = calls.find((c) => c.url === '/store/orders')!
    expect(sent.body).toMatchObject({
      deliveryType: 'Courier', paymentMethod: 'Online', contactName: 'Али', contactPhone: '+992900112233',
      addressId: 'a1', addressText: null, slotId: 's1', zoneId: 'z1',
    })
    expect(sent.key).toBeTruthy()
    expect(within(screen.getByLabelText('Состав заказа')).getByText(/WeakPhone X/)).toBeInTheDocument()
  })

  it('дорогой заказ с оплатой курьеру требует код из SMS', async () => {
    open('/checkout')
    await screen.findByDisplayValue('Душанбе, Рудаки 1')
    await userEvent.click(screen.getByLabelText(/Наличными курьеру/))
    await userEvent.click(screen.getByLabelText(/Согласен с офертой/))
    await userEvent.click(screen.getByRole('button', { name: 'Оформить заказ' }))
    expect(await screen.findByText('Введите 6 цифр из SMS')).toBeInTheDocument()
    expect(calls.some((c) => c.url === '/store/orders')).toBe(false)

    await userEvent.click(screen.getByRole('button', { name: 'Получить код' }))
    await waitFor(() => expect(calls.find((c) => c.url === '/store/orders/phone-code')?.body).toEqual({ phone: '+992900112233' }))
    await userEvent.type(screen.getByLabelText('Код из SMS'), '123456')
    await userEvent.click(screen.getByRole('button', { name: 'Оформить заказ' }))
    await screen.findByRole('heading', { name: /Спасибо за заказ/ })
    expect(calls.find((c) => c.url === '/store/orders')!.body).toMatchObject({ paymentMethod: 'CashOnDelivery', phoneCode: '123456' })
  })

  it('номер не из 9 цифр не проходит', async () => {
    open('/checkout')
    await screen.findByDisplayValue('Душанбе, Рудаки 1')
    const phone = screen.getByLabelText('Телефон получателя')
    await userEvent.clear(phone)
    await userEvent.type(phone, '12345')
    await userEvent.click(screen.getByLabelText(/Согласен с офертой/))
    await userEvent.click(screen.getByRole('button', { name: 'Оформить заказ' }))
    expect(await screen.findByText('Укажите 9 цифр номера')).toBeInTheDocument()
    expect(calls.some((c) => c.url === '/store/orders')).toBe(false)
  })

  it('самовывоз не отправляет адрес и слот', async () => {
    open('/checkout')
    await userEvent.click(await screen.findByLabelText('Самовывоз'))
    await userEvent.click(screen.getByLabelText(/Согласен с офертой/))
    await userEvent.click(screen.getByRole('button', { name: 'Оформить заказ' }))
    await screen.findByRole('heading', { name: /Спасибо за заказ/ })
    expect(calls.find((c) => c.url === '/store/orders')!.body).toMatchObject({ deliveryType: 'Pickup', addressText: null, slotId: null })
  })
})

describe('вспомогательное', () => {
  it('подпись слота', () => {
    expect(slotLabel({ id: '1', zoneId: 'z', date: '2026-12-10', from: '10:00:00', to: '12:00:00', freePlaces: 3 })).toBe('10.12, 10:00–12:00 (мест: 3)')
  })
})
