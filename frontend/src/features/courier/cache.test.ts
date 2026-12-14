import { beforeEach, describe, expect, it } from 'vitest'
import { ApiError } from '@/shared/api/client'
import { cached, forgetCourier, remember } from './cache'

const offline = () => Promise.reject(new TypeError('Failed to fetch'))

describe('копия заказов курьера', () => {
  beforeEach(() => localStorage.clear())

  it('без связи отдаёт последний ответ и заказы из списка', async () => {
    await cached('list:active', async () => [{ id: 'a' }])
    remember([{ id: 'a' }])
    await expect(cached('list:active', offline)).resolves.toEqual([{ id: 'a' }])
    await expect(cached('order:a', offline)).resolves.toEqual({ id: 'a' })
  })

  it('отказ сервера копией не подменяет, а после выхода копии нет', async () => {
    remember([{ id: 'a' }])
    await expect(cached('order:a', () => Promise.reject(new ApiError(403, 'нет')))).rejects.toThrow('нет')
    forgetCourier()
    await expect(cached('order:a', offline)).rejects.toThrow('Failed to fetch')
  })
})
