import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { tokenStore } from '@/shared/api/client'
import { fail, mockApi, openAt } from './testUtils'

const perms = { permissions: ['couriers.view', 'couriers.manage', 'couriers.tariffs', 'couriers.payouts', 'couriers.chat'] }
const courier = { id: 'c1', name: 'Рустам', phone: '+992901112233', email: null, isBlocked: false, transport: 'Car', status: 'Free', zoneIds: [], rating: 5 }
const stats = { from: '', to: '', delivered: 3, failed: 1, earnings: 60, cashCollected: 500, cardCollected: 0, cashHandedOver: 100, cashToHandOver: 400, shifts: 2, minutesOnShift: 600, rating: 5 }
const shift = { id: 's1', courierId: 'c1', date: '2026-12-12', from: '09:00:00', to: '18:00:00', zoneId: null, zoneName: null, note: null }
const card = { 'GET /admin/couriers': [courier], 'GET /admin/couriers/c1/stats': stats, 'GET /admin/couriers/c1/schedule': [shift] }

beforeEach(() => { vi.spyOn(window, 'confirm').mockReturnValue(true) })
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

describe('курьеры в панели', () => {
  it('тарифы: загрузка и сохранение', async () => {
    const calls = mockApi({ 'GET /admin/couriers': [courier], 'GET /admin/couriers/tariffs': { ratePerOrder: 20, ratePerFailed: 0 }, 'PUT /admin/couriers/tariffs': { ratePerOrder: 25, ratePerFailed: 0 } }, perms)
    openAt('/admin/couriers')
    const field = await screen.findByLabelText('За доставленный заказ, сом.')
    await userEvent.clear(field)
    await userEvent.type(field, '25')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить тарифы' }))
    expect(await screen.findByText('Сохранено.')).toBeInTheDocument()
    expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ ratePerOrder: 25, ratePerFailed: 0 })
  })

  it('карточка: долг и приём наличных', async () => {
    const calls = mockApi({ ...card, 'POST /admin/couriers/c1/cash-handover': { accepted: 400, cashToHandOver: 0 } }, perms)
    openAt('/admin/couriers/c1')
    expect(await screen.findByRole('heading', { name: 'Рустам' })).toBeInTheDocument()
    expect(await screen.findByText('Долг по наличным')).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Принять наличные, сом.'), '500')
    await userEvent.click(screen.getByRole('button', { name: 'Принять' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('К сдаче только')
    expect(calls.some((c) => c.url.endsWith('cash-handover'))).toBe(false)
    await userEvent.clear(screen.getByLabelText('Принять наличные, сом.'))
    await userEvent.type(screen.getByLabelText('Принять наличные, сом.'), '400')
    await userEvent.click(screen.getByRole('button', { name: 'Принять' }))
    await vi.waitFor(() => expect(calls.find((c) => c.url.endsWith('cash-handover'))?.body).toEqual({ amount: 400 }))
  })

  it('расписание: новая смена и ошибка пересечения', async () => {
    const calls = mockApi({ ...card, 'POST /admin/couriers/c1/schedule': () => fail('Смена пересекается с другой сменой курьера.', 409) }, perms)
    openAt('/admin/couriers/c1')
    await userEvent.click(await screen.findByRole('button', { name: 'Добавить смену' }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('пересекается')
    expect(calls.find((c) => c.method === 'POST' && c.url.endsWith('/schedule'))?.body).toMatchObject({ from: '09:00', to: '18:00', zoneId: null })
  })

  it('чат: открыть диалог и ответить', async () => {
    const calls = mockApi({
      'GET /admin/couriers': [courier],
      'GET /admin/couriers/chats': [{ courierId: 'c1', courierName: 'Рустам', lastText: 'Где клиент?', lastFromStaff: false, lastAt: '2026-12-11T08:00:00Z', unread: 1 }],
      'GET /admin/couriers/c1/chat': [{ id: 'm1', fromStaff: false, senderName: 'Рустам', text: 'Не открывают', createdAt: '2026-12-11T08:00:00Z', readAt: null }],
      'POST /admin/couriers/c1/chat': {},
    }, perms)
    openAt('/admin/chat')
    await userEvent.click(await screen.findByRole('button', { name: 'Открыть: Рустам' }))
    const thread = await screen.findByRole('region', { name: 'Переписка: Рустам' })
    expect(await within(thread).findByText('Не открывают')).toBeInTheDocument()
    await userEvent.type(within(thread).getByLabelText('Сообщение курьеру'), 'Звоню')
    await userEvent.click(within(thread).getByRole('button', { name: 'Отправить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'POST' && c.url.endsWith('/chat'))?.body).toEqual({ text: 'Звоню' }))
  })

  it('чат: ошибка сервера', async () => {
    mockApi({ 'GET /admin/couriers': [], 'GET /admin/couriers/chats': () => fail('Нет доступа.', 403) }, perms)
    openAt('/admin/chat')
    expect(await screen.findByRole('alert')).toHaveTextContent('Нет доступа.')
  })
})
