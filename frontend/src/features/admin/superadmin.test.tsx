import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { tokenStore } from '@/shared/api/client'
import { fail, mockApi, openAt } from './testUtils'

const boss = { type: 'SuperAdmin' }
const admin = (id: string, name: string) => ({ id, name, email: `${id}@x.tj`, phone: null, type: 'Admin', isBlocked: false, createdAt: '2026-01-01T00:00:00Z', lastLoginAt: null, roleTemplateIds: [], overrides: [], restriction: null })
const catalog = [{ module: 'Заказы', items: [{ code: 'orders.view', description: 'Просмотр заказов', requires: [] }, { code: 'orders.edit', description: 'Редактирование заказов', requires: ['orders.view'] }] }]
const base = { 'GET /superadmin/admins': [admin('ad1', 'Фарид'), admin('ad2', 'Зарина')], 'GET /superadmin/role-templates': [], 'GET /superadmin/permissions/catalog': catalog }

beforeEach(() => { vi.spyOn(window, 'confirm').mockReturnValue(true) })
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const openAccess = async () => userEvent.click(await screen.findByRole('button', { name: 'Права: Фарид' }))

describe('супер-админ', () => {
  it('отдельные права: запрет уходит в запрос', async () => {
    const calls = mockApi({ ...base, 'PUT /superadmin/admins/ad1/permissions': {} }, boss)
    openAt('/admin/admins')
    await openAccess()
    await userEvent.click(screen.getByText('Отдельные права'))
    await userEvent.click(await screen.findByRole('button', { name: 'Просмотр заказов' }))
    await userEvent.click(screen.getByRole('option', { name: 'Запретить' }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить права' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ roleTemplateIds: [], overrides: [{ permission: 'orders.view', effect: 'Deny' }] }))
  })

  it('ограничения: часы переводятся в UTC, без подтверждения не сохраняет', async () => {
    const confirm = vi.mocked(window.confirm)
    const calls = mockApi({ ...base, 'GET /admin/warehouses': [{ id: 'w1', name: 'Главный', address: null }], 'GET /admin/zones': [], 'GET /store/categories': [], 'PUT /superadmin/admins/ad1/restrictions': {} }, boss)
    openAt('/admin/admins')
    await openAccess()
    await userEvent.click(screen.getByRole('button', { name: 'Ограничения' }))
    await userEvent.click(await screen.findByRole('checkbox', { name: 'Главный' }))
    await userEvent.type(screen.getByLabelText('Вход с часа (Душанбе)'), '9')
    await userEvent.type(screen.getByLabelText('Вход до часа (Душанбе)'), '18')
    await userEvent.type(screen.getByLabelText('Лимит возврата, сом.'), '500')
    confirm.mockReturnValueOnce(false)
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить ограничения' }))
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить ограничения' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'PUT')?.body).toMatchObject({ warehouseIds: ['w1'], allowedHourFromUtc: 4, allowedHourToUtc: 13, maxRefundAmount: 500, maxDiscountPercent: null, accessExpiresAt: null, allowedIps: [] }))
  })

  it('предпросмотр и копирование прав', async () => {
    const calls = mockApi({
      ...base,
      'GET /superadmin/admins/ad1/preview': { userId: 'ad1', name: 'Фарид', canSignIn: true, signInBlockedReason: null, sections: [{ key: 'orders', title: 'Заказы' }], permissions: [{ code: 'orders.view', module: 'Заказы', description: 'Просмотр заказов', granted: true, source: 'template', templates: ['Менеджер'] }], warnings: ['Двухфакторная защита не настроена.'] },
      'POST /superadmin/admins/ad1/copy-permissions': {},
    }, boss)
    openAt('/admin/admins')
    await openAccess()
    await userEvent.click(screen.getByRole('button', { name: 'Предпросмотр' }))
    expect(await screen.findByText('Двухфакторная защита не настроена.')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Копирование' }))
    await userEvent.click(screen.getByRole('button', { name: 'Взять права у' }))
    await userEvent.click(screen.getByRole('option', { name: 'Зарина' }))
    await userEvent.click(screen.getByRole('button', { name: 'Скопировать права' }))
    await vi.waitFor(() => expect(calls.find((c) => c.url.endsWith('copy-permissions'))?.body).toEqual({ sourceId: 'ad2', copyRestrictions: false }))
  })

  it('удаление админа с подтверждением и ошибка', async () => {
    mockApi({ ...base, 'DELETE /superadmin/admins/ad1': () => fail('Нельзя удалить самого себя.') }, boss)
    openAt('/admin/admins')
    await userEvent.click(await screen.findByRole('button', { name: 'Удалить: Фарид' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('самого себя')
  })

  it('роли: зависимые права добавляются сами, удаление показывает ошибку', async () => {
    const calls = mockApi({
      'GET /superadmin/permissions/catalog': catalog,
      'GET /superadmin/role-templates': [{ id: 't1', name: 'Склад', description: null, isSystem: false, permissions: ['orders.view'] }],
      'GET /superadmin/role-templates/t1/usage': [{ id: 'ad1', name: 'Фарид', email: null, isBlocked: false }],
      'POST /superadmin/role-templates': {},
      'DELETE /superadmin/role-templates/t1': () => fail('Шаблон назначен админам.', 409),
    }, boss)
    openAt('/admin/roles')
    await userEvent.click(await screen.findByRole('button', { name: 'Кто использует: Склад' }))
    expect(await screen.findByText('Фарид')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Удалить: Склад' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('назначен')
    await userEvent.click(screen.getByRole('button', { name: 'Добавить роль' }))
    await userEvent.type(screen.getByLabelText('Название роли'), 'Оператор')
    await userEvent.click(await screen.findByRole('checkbox', { name: 'Редактирование заказов' }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'POST' && c.url.endsWith('role-templates'))?.body).toEqual({ name: 'Оператор', description: null, permissions: ['orders.edit', 'orders.view'] }))
  })

  it('настройки: отправляются только изменённые ключи', async () => {
    const settings = [
      { key: 'system.maintenance', title: 'Режим обслуживания', type: 'number', value: '0', isDefault: true, updatedAt: null },
      { key: 'store.company_name', title: 'Название компании', type: 'text', value: 'WeakStore', isDefault: true, updatedAt: null },
    ]
    const calls = mockApi({ 'GET /superadmin/settings': settings, 'PUT /superadmin/settings': settings }, boss)
    openAt('/admin/settings')
    await userEvent.click(await screen.findByRole('checkbox', { name: 'Режим обслуживания' }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ values: { 'system.maintenance': '1' } }))
  })

  it('настройки: ошибка загрузки', async () => {
    mockApi({ 'GET /superadmin/settings': () => fail('Только супер-админ.', 403) }, boss)
    openAt('/admin/settings')
    expect(await screen.findByRole('alert')).toHaveTextContent('Только супер-админ.')
  })

  it('запросы: одобрение с комментарием и ошибка', async () => {
    const calls = mockApi({
      'GET /superadmin/approval-requests': [{ id: 'r1', requestedByName: 'Фарид', action: 'payments.refund', payloadJson: '{"key":"k","payload":{"amount":900}}', status: 'Pending', decisionComment: null, createdAt: '2026-12-10T10:00:00Z', decidedAt: null }],
      'POST /superadmin/approval-requests/r1/decision': () => fail('Решение по запросу уже принято.', 409),
    }, boss)
    openAt('/admin/approvals')
    const card = await screen.findByRole('region', { name: 'payments.refund, Фарид' })
    expect(within(card).getByText('amount: 900')).toBeInTheDocument()
    await userEvent.type(within(card).getByLabelText('Комментарий к решению'), 'ок')
    await userEvent.click(within(card).getByRole('button', { name: 'Одобрить' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('уже принято')
    expect(calls.find((c) => c.url.endsWith('decision'))?.body).toEqual({ approve: true, comment: 'ок' })
  })

  it('журнал: экспорт', async () => {
    const calls = mockApi({ 'GET /superadmin/audit-log': { items: [], total: 0, page: 1, pageSize: 30 }, 'GET /superadmin/audit-log/export': () => new Response('a;b') }, boss)
    URL.createObjectURL = vi.fn(() => 'blob:x')
    URL.revokeObjectURL = vi.fn()
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
    openAt('/admin/audit')
    await userEvent.click(await screen.findByRole('button', { name: 'Скачать CSV' }))
    await vi.waitFor(() => expect(click).toHaveBeenCalled())
    expect(calls.some((c) => c.url === '/superadmin/audit-log/export')).toBe(true)
  })
})

describe('настройка фото вручения', () => {
  const settings = [{ key: 'delivery.photo_required_mode', title: 'Фото вручения', type: 'text', value: 'failed_only', isDefault: true, updatedAt: null }]

  it('выбирается из списка и сохраняется', async () => {
    const calls = mockApi({ 'GET /superadmin/settings': settings, 'PUT /superadmin/settings': settings }, boss)
    openAt('/admin/settings')
    await userEvent.click(await screen.findByRole('button', { name: 'Когда обязательно фото вручения' }))
    await userEvent.click(screen.getByRole('option', { name: 'Всегда' }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ values: { 'delivery.photo_required_mode': 'always' } }))
  })
})
