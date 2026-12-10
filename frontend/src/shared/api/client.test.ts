import { afterEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError, tokenStore } from './client'

const json = (status: number, body?: unknown, headers: Record<string, string> = {}) =>
  new Response(body === undefined ? null : JSON.stringify(body), { status, headers })

afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

describe('api client', () => {
  it('добавляет Bearer токен', async () => {
    tokenStore.set('abc')
    const f = vi.spyOn(globalThis, 'fetch').mockResolvedValue(json(200, { ok: 1 }))
    await api('/x')
    expect((f.mock.calls[0][1]!.headers as Headers).get('Authorization')).toBe('Bearer abc')
  })

  it('на 401 обновляет токен и повторяет запрос', async () => {
    tokenStore.set('old')
    const f = vi.spyOn(globalThis, 'fetch')
      .mockResolvedValueOnce(json(401))
      .mockResolvedValueOnce(json(200, { accessToken: 'new' }))
      .mockResolvedValueOnce(json(200, { v: 7 }))
    expect(await api<{ v: number }>('/data')).toEqual({ v: 7 })
    expect(f).toHaveBeenCalledTimes(3)
    expect(tokenStore.get()).toBe('new')
  })

  it('при неудачном refresh вызывает onExpired и бросает ApiError', async () => {
    tokenStore.set('old')
    const expired = vi.fn(); tokenStore.onExpired(expired)
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(json(401)).mockResolvedValueOnce(json(401))
    await expect(api('/data')).rejects.toBeInstanceOf(ApiError)
    expect(expired).toHaveBeenCalled()
  })

  it('сохраняет гостевой токен из заголовка', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(json(200, {}, { 'X-Guest-Token': 'g1' }))
    await api('/cart', { auth: false })
    expect(localStorage.getItem('wk_guest')).toBe('g1')
  })
})
