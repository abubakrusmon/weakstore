import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { tokenStore } from '@/shared/api/client'
import { fail, mockApi, openAt } from './testUtils'

const report = {
  type: 'sales', from: '2026-11-12', to: '2026-12-11', currency: 'TJS',
  summary: [{ key: 'orders', title: 'Заказов', type: 'number', value: 12 }, { key: 'revenue', title: 'Выручка', type: 'money', value: 4500 }],
  tables: [{ key: 'byProduct', title: 'По товарам', columns: [{ key: 'p', title: 'Товар', type: 'text' }, { key: 's', title: 'Доля', type: 'percent' }], rows: [{ p: 'Чехол', s: 12.5 }] }],
}

afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

describe('отчёты', () => {
  it('карточки и таблицы по описанию, вкладки по правам', async () => {
    const calls = mockApi({ 'GET /admin/reports/sales': report }, { permissions: ['reports.sales'] })
    openAt('/admin/reports')
    expect(await screen.findByText('Заказов')).toBeInTheDocument()
    expect(screen.getByText('4 500 сом.')).toBeInTheDocument()
    expect(within(screen.getByRole('table')).getByText('12,5 %')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Доставка' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Скачать Excel' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: '7 дней' }))
    await vi.waitFor(() => expect(calls.filter((c) => c.url.startsWith('/admin/reports/sales?from=')).length).toBe(2))
  })

  it('скачивает Excel запросом с токеном', async () => {
    const calls = mockApi({
      'GET /admin/reports/sales': report,
      'GET /admin/reports/sales/export': () => new Response('xlsx'),
    }, { permissions: ['reports.sales', 'reports.export'] })
    URL.createObjectURL = vi.fn(() => 'blob:x')
    URL.revokeObjectURL = vi.fn()
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
    openAt('/admin/reports')
    await userEvent.click(await screen.findByRole('button', { name: 'Скачать Excel' }))
    await vi.waitFor(() => expect(click).toHaveBeenCalled())
    expect(calls.some((c) => c.url.startsWith('/admin/reports/sales/export?from='))).toBe(true)
  })

  it('показывает ошибку сервера', async () => {
    mockApi({ 'GET /admin/reports/sales': () => fail('Период слишком длинный.') }, { permissions: ['reports.sales'] })
    openAt('/admin/reports')
    expect(await screen.findByRole('alert')).toHaveTextContent('Период слишком длинный.')
  })
})
