import { render, screen } from '@testing-library/react'
import { MemoryRouter, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from './router'

beforeEach(() => { vi.spyOn(globalThis, 'fetch').mockRejectedValue(new Error('offline')) })
afterEach(() => vi.restoreAllMocks())

const Tree = () => useRoutes(routes)
const open = (path: string) => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)

describe('роутинг', () => {
  it('показывает шапку с логотипом и каталог', async () => {
    vi.mocked(globalThis.fetch).mockImplementation(async (input) => {
      const u = String(input)
      const ok = (b: unknown) => new Response(JSON.stringify(b), { status: 200, headers: { 'Content-Type': 'application/json' } })
      if (u.includes('/auth/refresh')) return ok({ accessToken: 't' })
      if (u.includes('/auth/me')) return ok({ user: { id: 'u1', name: 'Али', email: null, phone: '+79000000000', type: 'Customer', mustChangePassword: false, twoFactorEnabled: false }, permissions: [] })
      return new Response('{}', { status: 404, headers: { 'Content-Type': 'application/json' } })
    })
    open('/catalog')
    expect(screen.getByLabelText('WeakStore, на главную')).toBeInTheDocument()
    expect(await screen.findByRole('heading', { name: 'Каталог' })).toBeInTheDocument()
  })
  it('404 для неизвестного пути', async () => {
    open('/nope')
    expect(await screen.findByRole('heading', { name: 'Страница не найдена' })).toBeInTheDocument()
  })
  it('гостя с закрытой страницы отправляет на вход', async () => {
    open('/admin')
    expect(await screen.findByRole('heading', { name: 'Вход' })).toBeInTheDocument()
  })
})
