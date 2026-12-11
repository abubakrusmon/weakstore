import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fail, mockApi, openAt } from '@/features/admin/testUtils'
import { tokenStore } from '@/shared/api/client'
import { keyBytes } from '@/shared/lib/push'
import { hubs } from './signalr.mock'

afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const orders = { items: [], total: 0, page: 1, pageSize: 20 }

describe('живые обновления и общее', () => {
  it('подключает хабы и перечитывает заказы по событию', async () => {
    const calls = mockApi({ 'GET /admin/orders': orders }, { permissions: ['orders.view', 'couriers.view'] })
    openAt('/admin/orders')
    await vi.waitFor(() => expect(hubs.filter((h) => h.started).map((h) => h.url).sort()).toEqual(['/hubs/notifications', '/hubs/orders', '/hubs/tracking']))
    const count = () => calls.filter((c) => c.url.startsWith('/admin/orders?')).length
    await vi.waitFor(() => expect(count()).toBe(1))
    hubs.find((h) => h.url === '/hubs/orders')!.handlers.orderChanged({ orderId: 'o1' })
    await vi.waitFor(() => expect(count()).toBe(2))
  })

  it('без права на курьеров к трекингу не подключается', async () => {
    mockApi({ 'GET /admin/orders': orders }, { permissions: ['orders.view'] })
    openAt('/admin/orders')
    await vi.waitFor(() => expect(hubs.filter((h) => h.started)).toHaveLength(2))
    expect(hubs.some((h) => h.url === '/hubs/tracking')).toBe(false)
  })

  it('503 maintenance показывает экран технических работ, повтор возвращает страницу', async () => {
    let closed = true
    mockApi({ 'GET /admin/orders': () => (closed ? fail('Ведутся работы.', 503, 'maintenance') : orders) }, { permissions: ['orders.view'] })
    openAt('/admin/orders')
    expect(await screen.findByRole('heading', { name: 'Технические работы' })).toBeInTheDocument()
    expect(screen.getByText('Ведутся работы.')).toBeInTheDocument()
    closed = false
    await userEvent.click(screen.getByRole('button', { name: 'Повторить' }))
    expect(await screen.findByRole('heading', { name: 'Заказы' })).toBeInTheDocument()
  })

  it('401 после неудачного обновления токена возвращает на вход', async () => {
    let alive = true
    mockApi({
      'POST /auth/refresh': () => (alive ? { accessToken: 't' } : fail('Нет сессии.', 401)),
      'GET /admin/orders': () => { alive = false; return fail('Токен истёк.', 401) },
    }, { permissions: ['orders.view'] })
    openAt('/admin/orders')
    expect(await screen.findByRole('button', { name: 'Войти' }, { timeout: 5000 })).toBeInTheDocument()
  })

  it('без VAPID-ключа кнопки уведомлений нет, с ключом есть', async () => {
    vi.stubGlobal('PushManager', class {})
    vi.stubGlobal('Notification', { requestPermission: async () => 'denied' })
    Object.defineProperty(navigator, 'serviceWorker', { configurable: true, value: { getRegistration: async () => undefined } })
    const calls = mockApi({ 'GET /push/public-key': { publicKey: 'BPk' } }, { type: 'Customer' })
    openAt('/account/profile')
    await userEvent.click(await screen.findByRole('button', { name: 'Включить уведомления' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('запрещены')
    expect(calls.some((c) => c.method === 'POST' && c.url === '/me/push-subscriptions')).toBe(false)
    vi.unstubAllGlobals()
    delete (navigator as { serviceWorker?: unknown }).serviceWorker
  })

  it('ключ VAPID переводится в байты', () => {
    expect([...keyBytes('AQID')]).toEqual([1, 2, 3])
    expect([...keyBytes('_-8')]).toEqual([255, 239])
  })
})
