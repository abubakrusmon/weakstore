import { render } from '@testing-library/react'
import { MemoryRouter, useRoutes } from 'react-router-dom'
import { vi } from 'vitest'
import { routes } from '@/app/router'

export const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

export interface Call { method: string; url: string; body?: any } // eslint-disable-line @typescript-eslint/no-explicit-any

type Reply = unknown | ((call: Call) => unknown)

/**
 * Подменяет fetch: ключ — «МЕТОД /путь» (без /api), значение — тело ответа, Response или функция.
 * Совпадение сначала по полному адресу, затем по адресу без query.
 */
export function mockApi(replies: Record<string, Reply>, user: { type?: string; permissions?: string[] } = {}) {
  const calls: Call[] = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input).replace('/api', '')
    const method = (init?.method ?? 'GET').toUpperCase()
    const body = typeof init?.body === 'string' ? JSON.parse(init.body) : init?.body
    const call = { method, url, body }
    calls.push(call)
    const key = [`${method} ${url}`, `${method} ${url.split('?')[0]}`].find((k) => k in replies)
    if (key) {
      const r = replies[key]
      const value = typeof r === 'function' ? (r as (c: Call) => unknown)(call) : r
      return value instanceof Response ? value.clone() : json(value ?? {})
    }
    if (url === '/auth/refresh') return json({ accessToken: 't' })
    if (url === '/auth/me') return json({
      user: { id: 'a1', name: 'Анвар', email: 'a@x.tj', phone: null, type: user.type ?? 'Admin', mustChangePassword: false, twoFactorEnabled: true },
      permissions: user.permissions ?? [],
    })
    return json({ detail: `Нет в моке: ${method} ${url}` }, 404)
  })
  return calls
}

const Tree = () => useRoutes(routes)
export const openAt = (path: string) => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)

export const fail = (detail: string, status = 400, code?: string) => json({ detail, code }, status)
