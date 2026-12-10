import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'
import { tokenStore } from '@/shared/api/client'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const staff = (type: 'Admin' | 'SuperAdmin') => ({ id: 'a1', name: 'Анвар', email: 'a@x.tj', phone: null, type, mustChangePassword: false, twoFactorEnabled: true })
const order = (n: number, status = 'Confirmed') => ({
  id: 'o' + n, number: n, status, deliveryType: 'Courier', paymentMethod: 'Online', paymentStatus: 'Authorized', contactName: 'Али', contactPhone: '+992900112233',
  addressText: 'Душанбе', subtotal: 1000, discount: 0, deliveryPrice: 100, total: 1100, createdAt: new Date().toISOString(), courierId: null,
  items: [{ variantId: 'v1', sku: 'S1', name: 'Чехол', unitPrice: 1000, quantity: 2, lineTotal: 2000 }], history: [],
})

let who: ReturnType<typeof staff>
let perms: string[]
let couriers: any[] // eslint-disable-line @typescript-eslint/no-explicit-any
let calls: { method: string; url: string; body?: any }[] = [] // eslint-disable-line @typescript-eslint/no-explicit-any

beforeEach(() => {
  who = staff('Admin'); perms = ['orders.view', 'couriers.view', 'couriers.manage']; calls = []
  couriers = [{ id: 'c1', name: 'Рустам', phone: '+992901112233', email: null, isBlocked: false, transport: 'Bicycle', status: 'Free', zoneIds: [], rating: 4.5 }]
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input).replace('/api', '')
    const method = (init?.method ?? 'GET').toUpperCase()
    const body = init?.body ? JSON.parse(String(init.body)) : undefined
    calls.push({ method, url, body })
    if (url === '/auth/refresh') return json({ accessToken: 't' })
    if (url === '/auth/me') return json({ user: who, permissions: perms })
    if (url.startsWith('/admin/orders?')) return json({ items: [order(1001), order(1002, 'Cancelled')], total: 2, page: 1, pageSize: 20 })
    if (url === '/admin/orders/o1001') return json(order(1001))
    if (url === '/admin/couriers' && method === 'GET') return json(couriers)
    if (url === '/admin/couriers' && method === 'POST') {
      couriers = [...couriers, { ...couriers[0], id: 'c2', name: body.name, phone: body.phone }]
      return json({ courier: couriers[1], temporaryPassword: 'Tmp-Pass-123' })
    }
    return json({}, 404)
  })
})
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const Tree = () => useRoutes(routes)
const open = (path: string) => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)

describe('панель администратора', () => {
  it('показывает боковое меню по правам и статистику', async () => {
    open('/admin')
    expect(await screen.findByRole('heading', { name: 'Здравствуйте, Анвар' })).toBeInTheDocument()
    const menu = screen.getByRole('complementary', { name: 'Меню панели' })
    expect(within(menu).getByRole('link', { name: /Заказы/ })).toBeInTheDocument()
    expect(within(menu).getByRole('link', { name: /Курьеры/ })).toBeInTheDocument()
    expect(within(menu).queryByRole('link', { name: /Склад/ })).not.toBeInTheDocument()
    expect(within(menu).queryByRole('link', { name: /Админы/ })).not.toBeInTheDocument()
    expect(await screen.findByText('Заказов всего')).toBeInTheDocument()
    expect((await screen.findAllByText(/^1 100 сом\.$/, { selector: 'strong' })).length).toBeGreaterThan(0) // выручка без отменённого
  })

  it('список заказов', async () => {
    open('/admin/orders')
    expect(await screen.findByRole('link', { name: '№1001' })).toBeInTheDocument()
    expect(within(screen.getByRole('table')).getByText('Отменён')).toBeInTheDocument()
  })

  it('курьеры: создание показывает временный пароль', async () => {
    open('/admin/couriers')
    expect(await screen.findByText('Рустам')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Добавить курьера' }))
    await userEvent.type(screen.getByLabelText('Имя'), 'Фарход')
    await userEvent.type(screen.getByLabelText('Телефон курьера'), '902223344')
    await userEvent.click(screen.getByRole('button', { name: 'Создать' }))
    expect(await screen.findByText('Tmp-Pass-123')).toBeInTheDocument()
    expect(calls.find((c) => c.method === 'POST' && c.url === '/admin/couriers')?.body).toMatchObject({ name: 'Фарход', phone: '+992902223344', transport: 'OnFoot' })
  })

  it('курьера не создать с неполным номером', async () => {
    open('/admin/couriers')
    await userEvent.click(await screen.findByRole('button', { name: 'Добавить курьера' }))
    await userEvent.type(screen.getByLabelText('Имя'), 'Фарход')
    await userEvent.type(screen.getByLabelText('Телефон курьера'), '9022')
    await userEvent.click(screen.getByRole('button', { name: 'Создать' }))
    expect(await screen.findByText('Укажите 9 цифр номера')).toBeInTheDocument()
    expect(calls.some((c) => c.method === 'POST' && c.url === '/admin/couriers')).toBe(false)
  })

  it('обычного админа не пускает в журнал действий', async () => {
    open('/admin/audit')
    expect(await screen.findByRole('heading', { name: 'Здравствуйте, Анвар' })).toBeInTheDocument()
  })

  it('супер-админ видит разделы управления', async () => {
    who = staff('SuperAdmin')
    open('/superadmin')
    const menu = await screen.findByRole('complementary', { name: 'Меню панели' })
    expect(within(menu).getByRole('link', { name: /Админы/ })).toBeInTheDocument()
    expect(within(menu).getByRole('link', { name: /Журнал действий/ })).toBeInTheDocument()
  })
})
