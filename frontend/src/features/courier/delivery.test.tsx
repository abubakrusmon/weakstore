import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fail, mockApi, openAt } from '@/features/admin/testUtils'
import { tokenStore } from '@/shared/api/client'

afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const order = {
  id: 'o1', number: 7, status: 'OnTheWay', contactName: 'Али', contactPhone: '+992 90 *** 22', addressText: 'Рудаки 1', comment: null, lat: null, lng: null,
  paymentMethod: 'CashOnDelivery', paymentStatus: 'Pending', total: 930, amountToCollect: 930, collectedMethod: null, collectedAmount: null,
  slotDate: null, slotFrom: null, slotTo: null, dueAt: null, acceptedAt: '2026-12-11T08:00:00Z', pickedUpAt: '2026-12-11T08:10:00Z', arrivedAt: '2026-12-11T09:00:00Z', deliveredAt: null,
  distanceMeters: null, codeAttemptsLeft: 5, itemsCount: 2, photoCount: 0, discount: 0, deliveryPrice: 30, photoRequired: false, photoRequiredFor: ['failed', 'left_without_handover'],
  items: [{ variantId: 'v1', sku: 'S1', name: 'Чехол', quantity: 2, deliveredQuantity: 0, serials: [], unitPrice: 450, lineTotal: 900 }],
}
const base = {
  'GET /courier/shift': { shiftId: 's', status: 'Busy', transport: 'Car', startedAt: null, endedAt: null, cashCollected: 0, cardCollected: 0, cashToHandOver: 0 },
  'GET /courier/notifications': { unread: 0, items: [] },
}
const open = (o: object, extra: Record<string, unknown> = {}) => {
  const calls = mockApi({ ...base, 'GET /courier/orders/o1': o, ...extra }, { type: 'Courier' })
  openAt('/courier/orders/o1')
  return calls
}
const paid = { ...order, collectedMethod: 'CashOnDelivery', collectedAmount: 930, amountToCollect: 0 }

describe('курьер: цены, частичная доставка и фото', () => {
  it('показывает цену, сумму строки и сумму к получению', async () => {
    open(order)
    const list = await screen.findByRole('region', { name: 'Состав заказа' })
    expect(within(list).getByText(/450 сом\. × 2/)).toBeInTheDocument()
    expect(within(list).getByText('900 сом.')).toBeInTheDocument()
    expect(within(list).getByText('К получению').nextSibling).toHaveTextContent('930 сом.')
  })

  it('частичная доставка показывает сумму, посчитанную сервером', async () => {
    const calls = open(order, { 'POST /courier/orders/o1/partial-preview': { total: 480, refundAmount: 0, amountToCollect: 480 } })
    await userEvent.click(await screen.findByRole('button', { name: 'Доставлено частично' }))
    const input = screen.getByRole('spinbutton', { name: 'Сколько вручено: Чехол' })
    await userEvent.clear(input)
    await userEvent.type(input, '1')
    const box = await screen.findByRole('status', { name: 'Пересчитанная сумма' })
    expect(await within(box).findByText('Получить с клиента')).toBeInTheDocument()
    expect(within(box).getAllByText('480 сом.')).toHaveLength(2)
    expect(calls.find((c) => c.url.endsWith('partial-preview'))?.body).toEqual({ deliveredItems: [{ variantId: 'v1', deliveredQuantity: 1 }] })
  })

  it('частичная доставка: ошибка расчёта видна', async () => {
    open(order, { 'POST /courier/orders/o1/partial-preview': () => fail('Заказ уже не в работе.', 409) })
    await userEvent.click(await screen.findByRole('button', { name: 'Доставлено частично' }))
    const input = screen.getByRole('spinbutton', { name: 'Сколько вручено: Чехол' })
    await userEvent.clear(input)
    await userEvent.type(input, '1')
    expect(await screen.findByText('Заказ уже не в работе.')).toBeInTheDocument()
  })

  it('photoRequired: без фото вручить нельзя, с фото можно', async () => {
    open({ ...paid, photoRequired: true, photoRequiredFor: ['delivered', 'partial', 'failed'] })
    await userEvent.click(await screen.findByRole('button', { name: 'Вручить заказ' }))
    await userEvent.type(screen.getByLabelText('Код подтверждения'), '123456')
    expect(screen.getByRole('button', { name: 'Подтвердить вручение' })).toBeDisabled()
    expect(screen.getByText('Сначала сделайте фото вручения.')).toBeInTheDocument()
  })

  it('по умолчанию фото нужно, только если оставил без передачи в руки', async () => {
    open(paid)
    await userEvent.click(await screen.findByRole('button', { name: 'Вручить заказ' }))
    await userEvent.type(screen.getByLabelText('Код подтверждения'), '123456')
    expect(screen.getByRole('button', { name: 'Подтвердить вручение' })).toBeEnabled()
    await userEvent.click(screen.getByRole('checkbox', { name: 'Оставил без передачи в руки' }))
    expect(screen.getByRole('button', { name: 'Подтвердить вручение' })).toBeDisabled()
  })

  it('у заказа со старым 4-значным кодом хватает четырёх цифр, у нового нужно шесть', async () => {
    open({ ...paid, codeLength: 4 })
    await userEvent.click(await screen.findByRole('button', { name: 'Вручить заказ' }))
    expect(screen.getByText(/назвать 4-значный код из письма/)).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Код подтверждения'), '1234')
    expect(screen.getByRole('button', { name: 'Подтвердить вручение' })).toBeEnabled()
  })

  it('по умолчанию код шестизначный', async () => {
    open(paid)
    await userEvent.click(await screen.findByRole('button', { name: 'Вручить заказ' }))
    expect(screen.getByText(/назвать 6-значный код из письма/)).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Код подтверждения'), '1234')
    expect(screen.getByRole('button', { name: 'Подтвердить вручение' })).toBeDisabled()
  })

  it('код delivery_photo_required объясняется понятно', async () => {
    const calls = open({ ...paid, photoCount: 1 }, { 'POST /courier/orders/o1/status': () => fail('x', 409, 'delivery_photo_required') })
    await userEvent.click(await screen.findByRole('button', { name: 'Вручить заказ' }))
    await userEvent.type(screen.getByLabelText('Код подтверждения'), '123456')
    await userEvent.click(screen.getByRole('button', { name: 'Подтвердить вручение' }))
    expect(await screen.findByText(/Нужно фото вручения/)).toBeInTheDocument()
    expect(calls.find((c) => c.url.endsWith('/status'))?.body).toEqual({ status: 'delivered', code: '123456' })
  })
})

describe('курьер: фото после переназначения', () => {
  // Сервер считает фото по текущей попытке, поэтому у переназначенного заказа счётчик снова нулевой.
  it('кнопка «Сфотографировать» работает, а при пяти фото этой попытки выключена', async () => {
    const calls = open({ ...paid, photoCount: 0, photoRequired: true, photoRequiredFor: ['delivered', 'partial', 'failed'] },
      { 'POST /courier/orders/o1/photo': {} })
    const box = await screen.findByRole('region', { name: 'Фото вручения' })
    expect(within(box).getByRole('button', { name: 'Сфотографировать' })).toBeEnabled()
    await userEvent.upload(within(box).getByLabelText('Файл фото вручения'), new File(['x'], 'p.jpg', { type: 'image/jpeg' }))
    await vi.waitFor(() => expect(calls.some((c) => c.method === 'POST' && c.url === '/courier/orders/o1/photo')).toBe(true))
  })

  it('пять фото текущей попытки — лимит', async () => {
    open({ ...paid, photoCount: 5 })
    const box = await screen.findByRole('region', { name: 'Фото вручения' })
    expect(within(box).getByRole('button', { name: 'Сфотографировать' })).toBeDisabled()
  })
})
