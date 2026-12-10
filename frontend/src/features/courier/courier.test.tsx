import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'
import { tokenStore } from '@/shared/api/client'
import { dueState, dushanbeDate, stageLabel, type CourierOrder } from './courierApi'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const me = { id: 'c1', name: 'Рустам', email: null, phone: '+992901112233', type: 'Courier', mustChangePassword: false, twoFactorEnabled: false }
const mk = (over: Partial<CourierOrder> = {}): CourierOrder => ({
  id: 'o1', number: 1001, status: 'AssignedToCourier', contactName: 'Али', contactPhone: '+992900112233', addressText: 'ул. Рудаки 10', comment: null,
  lat: 38.56, lng: 68.78, paymentMethod: 'CashOnDelivery', paymentStatus: 'Pending', total: 1100, amountToCollect: 1100, collectedMethod: null, collectedAmount: null,
  slotDate: null, slotFrom: '14:00:00', slotTo: '16:00:00', dueAt: new Date(Date.now() + 3600_000).toISOString(),
  acceptedAt: null, pickedUpAt: null, arrivedAt: null, deliveredAt: null, distanceMeters: 1500, codeAttemptsLeft: 5, itemsCount: 2,
  items: [{ variantId: 'v1', sku: 'S1', name: 'Чехол', quantity: 2, deliveredQuantity: null, serials: null }], ...over,
})
const offShift = { shiftId: null, status: 'OffShift', transport: null, startedAt: null, endedAt: null, cashCollected: 0, cardCollected: 0, cashToHandOver: 0 }

let order: CourierOrder
let shift: typeof offShift | Record<string, unknown>
let calls: { method: string; url: string; body?: any }[] = [] // eslint-disable-line @typescript-eslint/no-explicit-any

beforeEach(() => {
  order = mk(); shift = { ...offShift }; calls = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input).replace('/api', '')
    const method = (init?.method ?? 'GET').toUpperCase()
    const body = init?.body ? JSON.parse(String(init.body)) : undefined
    calls.push({ method, url, body })
    if (url === '/auth/refresh') return json({ accessToken: 't' })
    if (url === '/auth/me') return json({ user: me, permissions: [] })
    if (url === '/courier/shift') return json(shift)
    if (url === '/courier/shift/start') { shift = { ...offShift, shiftId: 's1', status: 'Free', transport: body.transport, startedAt: new Date().toISOString() }; return json(shift) }
    if (url.startsWith('/courier/orders?tab=')) return json([order])
    if (url === '/courier/orders/o1') return json(order)
    if (url === '/courier/orders/o1/accept') { order = { ...order, acceptedAt: new Date().toISOString() }; return json(order) }
    if (url === '/courier/orders/o1/payment') { order = { ...order, collectedMethod: body.method, collectedAmount: 1100 }; return json(order) }
    if (url === '/courier/orders/o1/status') {
      if (body.status === 'delivered' && body.code !== '123456') return json({ title: 'Неверный код', detail: 'Неверный код получения.', code: 'bad_delivery_code' }, 400)
      order = { ...order, status: body.status === 'delivered' ? 'Delivered' : order.status }
      return json(order)
    }
    return json({}, 404)
  })
})
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const Tree = () => useRoutes(routes)
const open = (path: string) => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)

describe('панель курьера', () => {
  it('показывает заказы и подсказку начать смену', async () => {
    open('/courier')
    expect(await screen.findByText('ул. Рудаки 10')).toBeInTheDocument()
    expect(screen.getByText('№ 1001')).toBeInTheDocument()
    expect(await screen.findByText(/Вы не на смене/)).toBeInTheDocument()
    expect(screen.getByText(/Получить 1\s?100 сом\./)).toBeInTheDocument()
  })

  it('начинает смену с выбранным транспортом', async () => {
    open('/courier/shift')
    await userEvent.click(await screen.findByRole('radio', { name: 'Авто' }))
    await userEvent.click(screen.getByRole('button', { name: 'Начать смену' }))
    expect(await screen.findByRole('button', { name: 'Завершить смену' })).toBeInTheDocument()
    expect(calls.find((c) => c.url === '/courier/shift/start')?.body).toEqual({ transport: 'Car' })
  })

  it('принимает заказ', async () => {
    open('/courier/orders/o1')
    await userEvent.click(await screen.findByRole('button', { name: 'Принять заказ' }))
    expect(await screen.findByRole('button', { name: 'Забрал со склада' })).toBeInTheDocument()
    expect(calls.some((c) => c.url === '/courier/orders/o1/accept' && c.method === 'POST')).toBe(true)
  })

  it('не даёт вручить, пока не получена оплата, и принимает код', async () => {
    order = mk({ status: 'OnTheWay', acceptedAt: 'x', arrivedAt: 'y' })
    open('/courier/orders/o1')
    const deliver = await screen.findByRole('button', { name: 'Вручить заказ' })
    expect(deliver).toBeDisabled()
    await userEvent.click(screen.getByRole('button', { name: 'Получил наличными' }))
    expect(await screen.findByText(/Получено:/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Вручить заказ' }))
    const sheet = await screen.findByRole('region', { name: 'Код получения' })
    await userEvent.type(within(sheet).getByLabelText('Код подтверждения'), '000000')
    await userEvent.click(within(sheet).getByRole('button', { name: 'Подтвердить вручение' }))
    expect(await screen.findByText('Неверный код получения.')).toBeInTheDocument()
    await userEvent.clear(within(sheet).getByLabelText('Код подтверждения'))
    await userEvent.type(within(sheet).getByLabelText('Код подтверждения'), '123456')
    await userEvent.click(within(sheet).getByRole('button', { name: 'Подтвердить вручение' }))
    expect(await screen.findByText(/Заказ завершён/)).toBeInTheDocument()
  })
})

describe('вспомогательные функции курьера', () => {
  it('срок доставки: ok, warn, bad', () => {
    const now = Date.now()
    expect(dueState(new Date(now + 3 * 3600_000).toISOString(), now)?.tone).toBe('ok')
    expect(dueState(new Date(now + 20 * 60_000).toISOString(), now)?.tone).toBe('warn')
    expect(dueState(new Date(now - 5 * 60_000).toISOString(), now)?.tone).toBe('bad')
    expect(dueState(null)).toBeNull()
  })
  it('дата по Душанбе (UTC+5)', () => {
    expect(dushanbeDate(0, new Date('2026-12-10T20:00:00Z'))).toBe('2026-12-11')
    expect(dushanbeDate(-6, new Date('2026-12-10T10:00:00Z'))).toBe('2026-12-04')
  })
  it('статусы заказа по-курьерски', () => {
    expect(stageLabel(mk())).toBe('Новый')
    expect(stageLabel(mk({ acceptedAt: 'x' }))).toBe('Принят')
    expect(stageLabel(mk({ status: 'OnTheWay', arrivedAt: 'x' }))).toBe('Я на месте')
  })
})
