import { screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fail, mockApi, openAt } from '@/features/admin/testUtils'
import { tokenStore } from '@/shared/api/client'

afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const shift = { shiftId: null, status: 'OffShift', transport: null, startedAt: null, endedAt: null, cashCollected: 0, cardCollected: 0, cashToHandOver: 0 }
const replies = { 'GET /courier/shift': shift, 'GET /courier/orders': [], 'GET /courier/notifications': { unread: 0, items: [] } }

describe('язык панелей', () => {
  it('курьер на английском', async () => {
    localStorage.setItem('wk_lang', 'en')
    mockApi(replies, { type: 'Courier' })
    openAt('/courier')
    expect(await screen.findByRole('heading', { name: 'Orders' })).toBeInTheDocument()
    expect(await screen.findByText(/You are not on a shift\./)).toBeInTheDocument()
    expect(screen.getByRole('tab', { name: 'Active' })).toBeInTheDocument()
  })

  it('ошибка сервера не переводится, кнопки переводятся', async () => {
    localStorage.setItem('wk_lang', 'tg')
    mockApi({ ...replies, 'GET /courier/orders': () => fail('Сервер занят.', 500) }, { type: 'Courier' })
    openAt('/courier')
    expect(await screen.findByRole('alert', undefined, { timeout: 8000 })).toHaveTextContent('Сервер занят.')
    expect(screen.getByRole('button', { name: 'Такрор' })).toBeInTheDocument()
  })
})
