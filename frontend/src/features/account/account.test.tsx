import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'
import { tokenStore } from '@/shared/api/client'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const customer = { id: 'u1', name: 'Али', email: 'ali@example.com', phone: '+992900112233', type: 'Customer', mustChangePassword: false, twoFactorEnabled: false, emailConfirmed: true }
const order = (over = {}) => ({
  id: 'o1', number: 1001, status: 'Confirmed', deliveryType: 'Courier', paymentMethod: 'Online', paymentStatus: 'Authorized',
  contactName: 'Али', contactPhone: '+992900112233', addressText: 'Душанбе, Рудаки 1', subtotal: 3000, discount: 0, deliveryPrice: 300, total: 3300,
  createdAt: '2026-12-09T10:00:00Z', items: [{ variantId: 'v1', sku: 'S1', name: 'Чехол', unitPrice: 3000, quantity: 1, lineTotal: 3000 }], history: [], ...over,
})

let calls: { method: string; url: string; body?: any }[] = [] // eslint-disable-line @typescript-eslint/no-explicit-any
let orders: ReturnType<typeof order>[]
let addresses: any[] // eslint-disable-line @typescript-eslint/no-explicit-any

beforeEach(() => {
  calls = []; orders = [order()]; addresses = [{ id: 'a1', text: 'Душанбе, Рудаки 1', lat: null, lng: null, isDefault: true }]
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input).replace('/api', '')
    const method = (init?.method ?? 'GET').toUpperCase()
    const body = init?.body ? JSON.parse(String(init.body)) : undefined
    calls.push({ method, url, body })
    if (url === '/auth/refresh') return json({ accessToken: 't' })
    if (url === '/auth/me') return json({ user: customer, permissions: [] })
    if (url === '/store/cart/') return json({ cartId: 'c', guestToken: null, items: [], subtotal: 0, promoCode: null, discount: 0, promoError: null, total: 0 })
    if (url.startsWith('/store/orders?')) return json({ items: orders, total: orders.length, page: 1, pageSize: 10 })
    if (url === '/store/orders/o1' && method === 'GET') return json(orders[0])
    if (url === '/store/orders/o1/cancel') { orders = [order({ status: 'Cancelled' })]; return json(orders[0]) }
    if (url === '/store/orders/o1/receipt') {
      return json({ number: 'WS-00001001', orderId: 'o1', orderNumber: 1001, generatedAt: '2026-12-09T10:05:00Z', currency: 'TJS', contactName: 'Али',
        lines: [{ sku: 'S1', name: 'Чехол', unitPrice: 3000, quantity: 1, deliveredQuantity: 0, lineTotal: 3000 }], subtotal: 3000, promoDiscount: 0, bonusDiscount: 0,
        deliveryPrice: 300, total: 3300, paymentMethod: 'Online', paymentStatus: 'Authorized', paidAmount: 0, refundedAmount: 0 })
    }
    if (url === '/account/addresses' && method === 'GET') return json(addresses)
    if (url === '/account/addresses' && method === 'POST') { addresses = [...addresses, { id: 'a2', ...body }]; return json(addresses[1]) }
    if (url === '/store/bonuses') return json({ balance: 120, isEnabled: true, accrualPercent: 5, maxSpendPercent: 30, lifetimeDays: 365, expiringSoon: 0, expiringAt: null,
      transactions: [{ id: 't1', type: 'Accrual', amount: 120, comment: 'Заказ №1000', createdAt: '2026-12-01T10:00:00Z', expiresAt: null }] })
    if (url === '/account/profile' && method === 'PUT') return json({ ...customer, name: body.name })
    return json({}, 404)
  })
})
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const Tree = () => useRoutes(routes)
const open = (path: string) => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)

describe('личный кабинет', () => {
  it('показывает список заказов со статусом и суммой', async () => {
    open('/account')
    expect(await screen.findByRole('link', { name: 'Заказ №1001' })).toBeInTheDocument()
    expect(screen.getByText('Подтверждён')).toBeInTheDocument()
    expect(screen.getByText(/3 300 сом\./)).toBeInTheDocument()
  })

  it('пустой список предлагает перейти в каталог', async () => {
    orders = []
    open('/account')
    expect(await screen.findByRole('heading', { name: 'Заказов пока нет' })).toBeInTheDocument()
  })

  it('карточка заказа: квитанция и отмена', async () => {
    open('/account/orders/o1')
    expect(await screen.findByRole('heading', { name: /Заказ №1001/ })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Квитанция' }))
    expect(await screen.findByRole('heading', { name: 'Квитанция WS-00001001' })).toBeInTheDocument()

    vi.spyOn(window, 'confirm').mockReturnValue(true)
    await userEvent.click(screen.getByRole('button', { name: 'Отменить заказ' }))
    expect(await screen.findByText('Отменён')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Отменить заказ' })).not.toBeInTheDocument()
  })

  it('добавляет адрес', async () => {
    open('/account/addresses')
    expect(await screen.findByText('Душанбе, Рудаки 1')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Добавить адрес' }))
    await userEvent.type(screen.getByLabelText('Адрес'), 'Худжанд, Ленина 5')
    await userEvent.type(screen.getByLabelText('Квартира'), '7')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await waitFor(() => expect(calls.find((c) => c.method === 'POST' && c.url === '/account/addresses')?.body).toMatchObject({ text: 'Худжанд, Ленина 5', apartment: '7', isDefault: false }))
    expect(await screen.findByText('Худжанд, Ленина 5')).toBeInTheDocument()
  })

  it('бонусы: баланс и история', async () => {
    open('/account/bonuses')
    expect(await screen.findByText('120 бонусов')).toBeInTheDocument()
    expect(screen.getByText('Начисление')).toBeInTheDocument()
  })

  it('профиль: сохраняет имя', async () => {
    open('/account/profile')
    const name = await screen.findByLabelText('Имя')
    await userEvent.clear(name)
    await userEvent.type(name, 'Алишер')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    expect(await screen.findByText('Профиль сохранён.')).toBeInTheDocument()
    expect(calls.find((c) => c.url === '/account/profile')?.body).toEqual({ name: 'Алишер', email: 'ali@example.com' })
  })
})
