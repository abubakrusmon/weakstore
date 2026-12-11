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
  who = staff('Admin'); perms = ['orders.view', 'couriers.view', 'couriers.manage', 'customers.view', 'customers.block', 'reviews.moderate', 'orders.assign_courier', 'delivery.zones.manage', 'products.view', 'products.create', 'products.edit']; calls = []
  couriers = [{ id: 'c1', name: 'Рустам', phone: '+992901112233', email: null, isBlocked: false, transport: 'Bicycle', status: 'Free', zoneIds: [], rating: 4.5 }]
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input).replace('/api', '')
    const method = (init?.method ?? 'GET').toUpperCase()
    const body = init?.body ? JSON.parse(String(init.body)) : undefined
    calls.push({ method, url, body })
    if (url === '/auth/refresh') return json({ accessToken: 't' })
    if (url === '/auth/me') return json({ user: who, permissions: perms })
    if (url.startsWith('/admin/dashboard')) return json({
      from: '2026-12-04', to: '2026-12-10', currency: 'TJS', orders: 2, delivered: 1, cancelled: 1, notDelivered: 0, byStatus: { Confirmed: 1, Cancelled: 1 },
      revenue: 1100, averageCheck: 1100, onTimeShare: 0.5, days: [{ date: '2026-12-10', orders: 2, delivered: 1, revenue: 1100 }],
      topProducts: [{ productId: 'p1', name: 'Чехол', quantity: 2, revenue: 2000 }],
      problemOrders: [{ id: 'o1002', number: 1002, status: 'Cancelled', reason: 'overdue', createdAt: '2026-12-10T08:00:00Z', dueAt: null }],
      couriersOnShift: null, lowStock: null, pendingReviews: null,
    })
    if (url.startsWith('/admin/customers?')) return json({ items: [{ id: 'u1', name: 'Мадина', phone: '+992 90 *** 22', email: null, isBlocked: false, createdAt: '2026-01-01T00:00:00Z', lastLoginAt: null, ordersCount: 3, totalSpent: 4500 }], total: 1, page: 1, pageSize: 30 })
    if (url === '/admin/customers/u1/block') return json({})
    if (url.startsWith('/admin/reviews?')) return json({ items: [{ id: 'r1', productId: 'p1', productName: 'Чехол', userId: 'u1', userName: 'Мадина', rating: 4, text: 'Хороший', status: 'Pending', rejectReason: null, createdAt: '2026-12-09T10:00:00Z', photoUrls: [] }], total: 1, page: 1, pageSize: 30 })
    if (url === '/admin/reviews/r1/moderate') return json({})
    if (url === '/admin/couriers/live') return json({ couriers: [{ id: 'c1', name: 'Рустам', phone: null, transport: 'Bicycle', status: 'Free', lat: 38.5, lng: 68.7, locationUpdatedAt: new Date().toISOString(), orders: [], locationAccuracy: 10, locationSuspicious: false }], unassigned: [{ id: 'o9', number: 9, status: 'Confirmed', addressText: 'ул. Рудаки', lat: null, lng: null, dueAt: null, acceptedAt: null, zoneId: null, total: 500 }] })
    if (url === '/admin/orders/o9/assign') return json({})
    if (url.startsWith('/superadmin/admins') && method === 'GET') return json([{ id: 'ad1', name: 'Фарид', email: 'f@x.tj', phone: null, type: 'Admin', isBlocked: false, createdAt: '2026-01-01T00:00:00Z', lastLoginAt: null, roleTemplateIds: [], overrides: [] }])
    if (url === '/superadmin/role-templates') return json([{ id: 't1', name: 'Менеджер заказов', description: 'Заказы', isSystem: true, permissions: ['orders.view'] }])
    if (url === '/superadmin/admins/ad1/permissions' && method === 'PUT') return json({})
    if (url === '/store/categories') return json([{ id: 'c1', parentId: null, name: 'Смартфоны', slug: 'phones', sortOrder: 1 }])
    if (url === '/store/brands') return json([{ id: 'b1', name: 'Acme' }])
    if (url === '/admin/categories/c1/attributes') return json([{ id: 'd1', categoryId: 'c1', code: 'color', name: 'Цвет', type: 'Text', unit: null, isFilterable: true, isComparable: true, sortOrder: 1, options: ['Чёрный', 'Белый'] }])
    if (url === '/admin/products' && method === 'POST') return json({ id: 'p9', name: body.name, slug: body.slug, status: 'Draft', images: [], variants: [] })
    if (url === '/admin/products/p1' && method === 'GET') return json({ id: 'p1', categoryId: 'c1', brandId: 'b1', name: 'Телефон X', slug: 'telefon-x', description: 'Описание', status: 'Published', images: ['/img/a.jpg'], warrantyMonths: 12, packageContents: ['Зарядка'], attributes: { color: 'Чёрный' }, variants: [{ id: 'v1', sku: 'X-128', name: '128 ГБ', price: 3000, oldPrice: null, isActive: true, quantity: 5, reserved: 0, weightGrams: 200, options: { Память: '128' } }] })
    if (url === '/admin/products/p1' && method === 'PUT') return json({ id: 'p1', name: body.name, slug: body.slug, status: body.status, images: ['/img/a.jpg'], variants: [] })
    if (url === '/admin/zones') return json([{ id: 'z1', name: 'Центр', price: 15, freeFrom: 300, minOrderAmount: 50, expressEnabled: true, isActive: true }])
    if (url.startsWith('/admin/orders?')) return json({ items: [order(1001), order(1002, 'Cancelled')], total: 2, page: 1, pageSize: 20 })
    if (url === '/admin/orders/o1001') return json(order(1001))
    if (url === '/admin/couriers/c1/reset-password') return json({ detail: 'Курьер не найден.' }, 404)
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
    expect(await screen.findByText('Заказов за период')).toBeInTheDocument()
    expect((await screen.findAllByText(/^1 100 сом\.$/, { selector: 'strong' })).length).toBeGreaterThan(0)
    expect(screen.getByText('Просрочен')).toBeInTheDocument()
  })

  it('список заказов', async () => {
    open('/admin/orders')
    expect(await screen.findByRole('link', { name: '№1001' })).toBeInTheDocument()
    expect(within(screen.getByRole('table')).getByText('Отменён')).toBeInTheDocument()
  })

  it('курьеры: сброс пароля с подтверждением и ошибка', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    open('/admin/couriers')
    const button = await screen.findByRole('button', { name: 'Сбросить пароль: Рустам' })
    await userEvent.click(button)
    expect(calls.some((c) => c.url === '/admin/couriers/c1/reset-password')).toBe(false)

    confirm.mockReturnValue(true)
    await userEvent.click(button)
    expect(await screen.findByRole('alert')).toHaveTextContent('Курьер не найден.')
    expect(calls.some((c) => c.method === 'POST' && c.url === '/admin/couriers/c1/reset-password')).toBe(true)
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

  it('покупатели: блокировка', async () => {
    open('/admin/customers')
    expect(await screen.findByText('Мадина')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Заблокировать' }))
    expect(calls.find((c) => c.url === '/admin/customers/u1/block')?.body).toEqual({ block: true })
  })

  it('отзывы: опубликовать и отклонить с причиной', async () => {
    open('/admin/reviews')
    expect(await screen.findByText('Хороший')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Опубликовать' }))
    expect(calls.find((c) => c.url === '/admin/reviews/r1/moderate')?.body).toEqual({ approve: true, reason: null })
    await userEvent.click(screen.getByRole('button', { name: 'Отклонить…' }))
    expect(screen.getByRole('button', { name: 'Отклонить' })).toBeDisabled()
    await userEvent.type(screen.getByLabelText('Причина отклонения'), 'Спам')
    await userEvent.click(screen.getByRole('button', { name: 'Отклонить' }))
    expect(calls.filter((c) => c.url === '/admin/reviews/r1/moderate').at(-1)?.body).toEqual({ approve: false, reason: 'Спам' })
  })

  it('диспетчерская показывает заказ без курьера и курьера', async () => {
    open('/admin/dispatch')
    expect(await screen.findByText('Без курьера (1)')).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Курьер Рустам' })).toBeInTheDocument()
  })

  it('зоны: список с ценой доставки', async () => {
    open('/admin/zones')
    expect(await screen.findByText('Центр')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Добавить зону' })).toBeInTheDocument()
  })

  it('новый товар: проверка полей и создание с вариантом', async () => {
    open('/admin/products/new')
    await userEvent.type(await screen.findByLabelText('Название'), 'Чехол Про')
    expect(screen.getByLabelText('Адрес страницы (slug)')).toHaveValue('chehol-pro')
    await userEvent.click(screen.getByRole('button', { name: 'Создать товар' }))
    expect(await screen.findByText('Выберите категорию')).toBeInTheDocument()
    expect(calls.some((c) => c.method === 'POST' && c.url === '/admin/products')).toBe(false)

    await userEvent.click(screen.getByLabelText('Категория'))
    await userEvent.click(await screen.findByRole('option', { name: 'Смартфоны' }))
    await userEvent.type(screen.getByLabelText('Артикул (SKU)'), 'CH-1')
    await userEvent.type(screen.getByLabelText('Название варианта'), 'Чёрный')
    await userEvent.type(screen.getByLabelText('Цена, сом.'), '99,5')
    await userEvent.click(screen.getByRole('button', { name: 'Создать товар' }))
    await vi.waitFor(() => expect(calls.some((c) => c.method === 'POST' && c.url === '/admin/products')).toBe(true))
    const body = calls.find((c) => c.method === 'POST' && c.url === '/admin/products')!.body
    expect(body).toMatchObject({ categoryId: 'c1', name: 'Чехол Про', slug: 'chehol-pro', publish: false, variants: [{ sku: 'CH-1', price: 99.5, initialQuantity: 0 }] })
  })

  it('правка товара: форма заполняется и сохраняет id варианта', async () => {
    open('/admin/products/p1')
    expect(await screen.findByDisplayValue('Телефон X')).toBeInTheDocument()
    expect(await screen.findByDisplayValue('X-128')).toBeInTheDocument()
    await userEvent.clear(screen.getByLabelText('Цена, сом.'))
    await userEvent.type(screen.getByLabelText('Цена, сом.'), '3500')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.some((c) => c.method === 'PUT' && c.url === '/admin/products/p1')).toBe(true))
    const body = calls.find((c) => c.method === 'PUT' && c.url === '/admin/products/p1')!.body
    expect(body.images).toBeNull()
    expect(body.variants[0]).toMatchObject({ id: 'v1', sku: 'X-128', price: 3500, options: { Память: '128' } })
    expect(body.attributes).toEqual({ color: 'Чёрный' })
  })

  it('супер-админ выдаёт админу роли', async () => {
    who = staff('SuperAdmin')
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    open('/admin/admins')
    expect(await screen.findByText('Нет прав')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Права: Фарид' }))
    await userEvent.click(await screen.findByRole('checkbox', { name: /Менеджер заказов/ }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить права' }))
    await vi.waitFor(() => expect(calls.some((c) => c.method === 'PUT' && c.url === '/superadmin/admins/ad1/permissions')).toBe(true))
    expect(calls.find((c) => c.url === '/superadmin/admins/ad1/permissions')?.body).toEqual({ roleTemplateIds: ['t1'], overrides: [] })
  })
})
