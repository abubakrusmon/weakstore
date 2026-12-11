import { screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { tokenStore } from '@/shared/api/client'
import { mockApi, openAt } from './testUtils'

afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const perms = { permissions: ['orders.view', 'stock.view', 'couriers.view', 'couriers.manage'] }
const order = { id: 'o1', number: 5, status: 'Confirmed', paymentStatus: 'Authorized', contactName: 'Али', contactPhone: '+992', total: 10, createdAt: '2026-12-10T08:00:00Z' }

describe('старые экраны панели на других языках', () => {
  it('заказы на английском, включая статусы', async () => {
    localStorage.setItem('wk_lang', 'en')
    mockApi({ 'GET /admin/orders': { items: [order], total: 1, page: 1, pageSize: 20 } }, perms)
    openAt('/admin/orders')
    expect(await screen.findByRole('heading', { name: 'Orders' })).toBeInTheDocument()
    expect(await screen.findByRole('cell', { name: 'Confirmed' })).toBeInTheDocument()
    expect(screen.getByText('Amount held on the card')).toBeInTheDocument()
    expect(screen.getByRole('textbox', { name: 'Search orders' })).toBeInTheDocument()
  })

  it('курьеры на таджикском; имя из API не переводится', async () => {
    localStorage.setItem('wk_lang', 'tg')
    mockApi({ 'GET /admin/couriers': [{ id: 'c1', name: 'Свободен', phone: null, transport: 'Car', status: 'Free', isBlocked: false, rating: 5, zoneIds: [] }] }, perms)
    openAt('/admin/couriers')
    expect(await screen.findByRole('heading', { name: 'Курерҳо' })).toBeInTheDocument()
    expect(await screen.findByRole('link', { name: 'Свободен' })).toBeInTheDocument()
    expect(screen.getByRole('cell', { name: 'Озод' })).toBeInTheDocument()
  })
})
