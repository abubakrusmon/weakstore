import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'
import { tokenStore } from '@/shared/api/client'
import { dueState, dushanbeDate, stageLabel, type CourierOrder, type RouteStop } from './courierApi'
import { resetNet } from './net'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const me = { id: 'c1', name: 'Рустам', email: null, phone: '+992901112233', type: 'Courier', mustChangePassword: false, twoFactorEnabled: false }
const mk = (over: Partial<CourierOrder> = {}): CourierOrder => ({
  id: 'o1', number: 1001, status: 'AssignedToCourier', contactName: 'Али', contactPhone: '+992900112233', addressText: 'ул. Рудаки 10', comment: null,
  lat: 38.56, lng: 68.78, paymentMethod: 'CashOnDelivery', paymentStatus: 'Pending', total: 1100, amountToCollect: 1100, collectedMethod: null, collectedAmount: null,
  slotDate: null, slotFrom: '14:00:00', slotTo: '16:00:00', dueAt: new Date(Date.now() + 3600_000).toISOString(),
  acceptedAt: null, pickedUpAt: null, arrivedAt: null, deliveredAt: null, photoCount: 0, distanceMeters: 1500, codeAttemptsLeft: 5, itemsCount: 2,
  items: [{ variantId: 'v1', sku: 'S1', name: 'Чехол', quantity: 2, deliveredQuantity: 0, serials: null }], ...over,
})
const offShift = { shiftId: null, status: 'OffShift', transport: null, startedAt: null, endedAt: null, cashCollected: 0, cardCollected: 0, cashToHandOver: 0 }

let order: CourierOrder
let shift: typeof offShift | Record<string, unknown>
let calls: { method: string; url: string; body?: any }[] = [] // eslint-disable-line @typescript-eslint/no-explicit-any
let messages: Record<string, unknown>[] = []
let feed: { unread: number; items: unknown[] }
/** Позволяет отдельному тесту подменить ответ сервера. */
let override: ((url: string) => Response | null) | null = null

const stop = (n: number, over: Partial<RouteStop> = {}): RouteStop => ({
  position: n, orderId: `o${n}`, number: 1000 + n, status: 'OnTheWay', addressText: `Точка ${n}`, lat: 38.5 + n / 100, lng: 68.7,
  slotDate: null, slotFrom: null, slotTo: null, dueAt: null, distanceFromPreviousMeters: 800, etaAt: '2026-12-11T09:30:00Z', isLate: false, ...over,
})
const sent = (url: string) => calls.filter((c) => c.url === url && c.method !== 'GET')

beforeEach(() => {
  order = mk(); shift = { ...offShift }; calls = []; messages = []; feed = { unread: 0, items: [] }; override = null
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input).replace('/api', '')
    const method = (init?.method ?? 'GET').toUpperCase()
    const body = typeof init?.body === 'string' ? JSON.parse(init.body) : init?.body
    calls.push({ method, url, body })
    const special = override?.(url)
    if (special) return special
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
      order = { ...order, status: body.status === 'delivered' ? 'Delivered' : body.status === 'partial' ? 'PartiallyDelivered' : order.status }
      return json(order)
    }
    if (url === '/courier/route') return json({ isManual: false, distanceSource: 'straight', stops: [stop(1, { isLate: true }), stop(2)] })
    if (url === '/courier/route/order') return json({ isManual: true, distanceSource: 'straight', stops: (body.orderIds as string[]).map((id) => stop(Number(id.slice(1)))) })
    if (url === '/courier/orders/o1/call-number') return json({ number: '+992440000000', extension: '321', expiresAt: new Date(Date.now() + 600_000).toISOString() })
    if (url === '/courier/orders/o1/photo') { order = { ...order, photoCount: order.photoCount + 1 }; return json({ id: 'p1' }) }
    if (url.startsWith('/courier/chat')) {
      if (method === 'GET') return json(messages)
      messages = [...messages, { id: 'm1', fromStaff: false, senderName: null, text: body.text, createdAt: new Date().toISOString(), readAt: null }]
      return json(messages[0])
    }
    if (url.startsWith('/courier/notifications')) {
      if (url.endsWith('/read')) { feed = { unread: 0, items: [] }; return new Response(null, { status: 204 }) }
      return json(feed)
    }
    if (url.startsWith('/courier/schedule')) return json([{ id: 'e1', date: dushanbeDate(0), from: '09:00:00', to: '18:00:00', zoneName: 'Центр', note: null }])
    return json({}, 404)
  })
})
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear(); resetNet() })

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

  it('переключает тёмную тему и запоминает выбор', async () => {
    open('/courier')
    await userEvent.click(await screen.findByRole('button', { name: 'Включить тёмную тему' }))
    expect(document.documentElement).toHaveAttribute('data-theme', 'dark')
    expect(localStorage.getItem('wk_theme')).toBe('dark')
    await userEvent.click(screen.getByRole('button', { name: 'Включить светлую тему' }))
    expect(document.documentElement).not.toHaveAttribute('data-theme')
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

describe('панель курьера: маршрут, звонок, фото, частичная доставка, чат', () => {
  const onWay = () => mk({ status: 'OnTheWay', acceptedAt: 'x', arrivedAt: 'y', items: [
    { variantId: 'v1', sku: 'S1', name: 'Чехол', quantity: 2, deliveredQuantity: 0, serials: null },
    { variantId: 'v2', sku: 'S2', name: 'Кабель', quantity: 1, deliveredQuantity: 0, serials: null },
  ] })

  it('меняет порядок маршрута и сохраняет его', async () => {
    open('/courier/route')
    expect(await screen.findByText('опаздываете')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Открыть маршрут в картах' })).toHaveAttribute('href', 'https://yandex.com/maps/?rtext=~38.51,68.7~38.52,68.7&rtt=auto')
    expect(screen.queryByRole('button', { name: 'Сохранить порядок' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Ниже: заказ 1001' }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить порядок' }))
    expect(await screen.findByText(/Порядок задан вами/)).toBeInTheDocument()
    expect(sent('/courier/route/order')[0]).toMatchObject({ method: 'PUT', body: { orderIds: ['o2', 'o1'] } })
  })

  it('запрашивает подменный номер и не даёт ссылку на настоящий', async () => {
    order = mk({ contactPhone: '+992*****2233' })
    open('/courier/orders/o1')
    await userEvent.click(await screen.findByRole('button', { name: 'Позвонить' }))
    const link = await screen.findByRole('link', { name: 'Позвонить по номеру +992440000000, добавочный 321' })
    expect(link).toHaveAttribute('href', 'tel:+992440000000,321')
    expect(screen.getByText(/Номер действует до/)).toBeInTheDocument()
    expect(document.querySelectorAll('a[href^="tel:"]')).toHaveLength(1)
  })

  it('после истечения срока предлагает запросить номер заново', async () => {
    override = (url) => url.endsWith('/call-number') ? json({ number: '+992440000000', expiresAt: new Date(Date.now() - 1000).toISOString() }) : null
    open('/courier/orders/o1')
    await userEvent.click(await screen.findByRole('button', { name: 'Позвонить' }))
    expect(await screen.findByText(/Срок номера истёк/)).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /Позвонить по номеру/ })).not.toBeInTheDocument()
  })

  it('проверяет тип и размер фото до отправки, затем загружает', async () => {
    order = onWay()
    open('/courier/orders/o1')
    const input = await screen.findByLabelText('Файл фото вручения')
    await userEvent.upload(input, new File(['x'], 'a.gif', { type: 'image/gif' }))
    expect(screen.getByText('Нужна картинка в формате JPEG, PNG или WebP.')).toBeInTheDocument()
    await userEvent.upload(input, new File([new Uint8Array(5 * 1024 * 1024 + 1)], 'big.jpg', { type: 'image/jpeg' }))
    expect(screen.getByText('Файл слишком большой (максимум 5 МБ).')).toBeInTheDocument()
    expect(sent('/courier/orders/o1/photo')).toHaveLength(0)
    await userEvent.upload(input, new File(['x'], 'ok.jpg', { type: 'image/jpeg' }))
    expect(await screen.findByText('Приложено фото: 1 из 5')).toBeInTheDocument()
    expect((sent('/courier/orders/o1/photo')[0].body as FormData).get('file')).toBeInstanceOf(File)
  })

  it('частичная доставка требует причину и отправляет вручённые позиции', async () => {
    order = onWay()
    open('/courier/orders/o1')
    await userEvent.click(await screen.findByRole('button', { name: 'Доставлено частично' }))
    const sheet = within(screen.getByRole('region', { name: 'Частичная доставка' }))
    await userEvent.click(sheet.getByRole('checkbox', { name: 'Вручено: Кабель' }))
    await userEvent.type(sheet.getByLabelText('Код подтверждения'), '123456')
    await userEvent.click(sheet.getByRole('button', { name: 'Подтвердить частичную доставку' }))
    expect(sheet.getByRole('alert')).toHaveTextContent('Укажите причину')
    expect(sent('/courier/orders/o1/status')).toHaveLength(0)
    await userEvent.type(sheet.getByLabelText('Причина (обязательно)'), 'Не взял кабель')
    await userEvent.click(sheet.getByRole('button', { name: 'Подтвердить частичную доставку' }))
    expect(await screen.findByText(/Заказ завершён/)).toBeInTheDocument()
    expect(sent('/courier/orders/o1/status')[0].body).toEqual({
      status: 'partial', reason: 'Не взял кабель', code: '123456',
      deliveredItems: [{ variantId: 'v1', deliveredQuantity: 2 }, { variantId: 'v2', deliveredQuantity: 0 }],
    })
  })

  it('отправляет сообщение диспетчеру, пустое — нельзя', async () => {
    open('/courier/chat')
    const field = await screen.findByLabelText('Сообщение диспетчеру')
    const button = screen.getByRole('button', { name: 'Отправить' })
    await userEvent.type(field, '   ')
    expect(button).toBeDisabled()
    await userEvent.type(field, 'Буду через 10 минут')
    await userEvent.click(button)
    const list = await screen.findByRole('list', { name: 'Сообщения' })
    expect(within(list).getByText('Буду через 10 минут')).toBeInTheDocument()
    expect(sent('/courier/chat')[0].body).toEqual({ text: 'Буду через 10 минут' })
    await waitFor(() => expect(field).toHaveValue(''))
  })

  it('показывает график и счётчик уведомлений', async () => {
    feed = { unread: 2, items: [{ id: 'n1', kind: 'assigned', title: 'Новый заказ', text: 'Заказ № 1001', orderId: 'o1', createdAt: new Date().toISOString(), isRead: false }] }
    open('/courier/shift')
    expect(await screen.findByText('09:00–18:00')).toBeInTheDocument()
    await userEvent.click(await screen.findByRole('link', { name: 'Уведомления, непрочитанных: 2' }))
    await userEvent.click(await screen.findByRole('button', { name: 'Прочитать все' }))
    expect(await screen.findByText('Уведомлений пока нет.')).toBeInTheDocument()
  })

  it('при обслуживании показывает «Технические работы»', async () => {
    override = (url) => url.startsWith('/courier/') ? json({ detail: 'Ведутся технические работы.', code: 'maintenance' }, 503) : null
    open('/courier')
    expect(await screen.findByRole('heading', { name: 'Технические работы' }, { timeout: 4000 })).toBeInTheDocument()
    override = null
    await userEvent.click(screen.getByRole('button', { name: 'Повторить' }))
    expect(await screen.findByText('ул. Рудаки 10')).toBeInTheDocument()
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
