import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fail, mockApi, openAt } from '@/features/admin/testUtils'
import { tokenStore } from '@/shared/api/client'
import { hubs } from '@/shared/realtime/signalr.mock'

afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const admin = { id: 'a1', name: 'Анвар', email: 'a@x.tj', phone: null, type: 'Admin', mustChangePassword: true, twoFactorEnabled: true }
const orders = { items: [], total: 0, page: 1, pageSize: 20 }

/** Сервер помнит, временный ли пароль, и после смены отдаёт новый ответ /auth/me. */
function server(change: () => unknown = () => ({}), temporary = true) {
  const state = { temporary }
  const calls = mockApi({
    'GET /auth/me': () => ({ user: { ...admin, mustChangePassword: state.temporary }, permissions: ['orders.view'], mustChangePassword: state.temporary }),
    'POST /auth/change-password': () => { const r = change(); if (!(r instanceof Response)) state.temporary = false; return r },
    'POST /auth/logout': {},
    'GET /admin/orders': orders,
  })
  return { calls, state }
}

const field = (name: string | RegExp) => screen.getByLabelText(name, { selector: 'input' })
async function fill(current: string, next: string, repeat = next) {
  for (const [name, value] of [[/^Текущий/, current], ['Новый пароль', next], ['Повторите пароль', repeat]] as const) {
    await userEvent.clear(field(name))
    if (value) await userEvent.type(field(name), value)
  }
  await userEvent.click(screen.getByRole('button', { name: 'Сменить пароль' }))
}
const title = () => screen.findByRole('heading', { name: 'Смена пароля' })

describe('принудительная смена пароля', () => {
  it.each(['/admin/orders', '/admin', '/', '/about', '/catalog', '/courier'])('с временным паролем %s ведёт на смену пароля', async (path) => {
    server()
    openAt(path)
    expect(await title()).toBeInTheDocument()
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Назад' })).not.toBeInTheDocument()
    expect(hubs).toHaveLength(0)
  })

  it('у каждого поля есть глазок', async () => {
    server()
    openAt('/change-password')
    await title()
    const eyes = screen.getAllByRole('button', { name: 'Показать' })
    expect(eyes).toHaveLength(3)
    expect(field('Текущий (временный) пароль')).toHaveAttribute('type', 'password')
    await userEvent.click(eyes[0])
    expect(field('Текущий (временный) пароль')).toHaveAttribute('type', 'text')
  })

  it('проверяет поля до отправки', async () => {
    const { calls } = server()
    openAt('/change-password')
    await title()
    await fill('', 'Brand-New-1')
    expect(screen.getByRole('alert')).toHaveTextContent('Введите текущий пароль.')
    await fill('Temp-1234', 'short')
    expect(screen.getByRole('alert')).toHaveTextContent('не короче 8')
    await fill('Temp-1234', 'Brand-New-1', 'Brand-New-2')
    expect(screen.getByRole('alert')).toHaveTextContent('Пароли не совпадают.')
    expect(calls.some((c) => c.url === '/auth/change-password')).toBe(false)
  })

  it.each([
    ['bad_old_password', 'Текущий пароль указан неверно.'],
    ['password_unchanged', 'должен отличаться от текущего'],
  ])('объясняет ошибку %s и остаётся на странице', async (code, text) => {
    server(() => fail('x', 400, code))
    openAt('/change-password')
    await title()
    await fill('Temp-1234', 'Brand-New-1')
    expect(await screen.findByRole('alert')).toHaveTextContent(text)
    expect(await title()).toBeInTheDocument()
  })

  it('после успеха обновляет сессию и открывает панель своей роли', async () => {
    const { calls } = server()
    openAt('/admin/orders')
    await title()
    await fill('Temp-1234', 'Brand-New-1')
    expect(await screen.findByRole('heading', { name: 'Здравствуйте, Анвар' })).toBeInTheDocument()
    expect(calls.find((c) => c.url === '/auth/change-password')?.body).toEqual({ currentPassword: 'Temp-1234', newPassword: 'Brand-New-1' })
    expect(calls.filter((c) => c.url === '/auth/refresh').length).toBeGreaterThan(1)
  })

  it('ответ 403 password_change_required переводит на смену пароля', async () => {
    mockApi({
      'GET /auth/me': { user: { ...admin, mustChangePassword: false }, permissions: ['orders.view'] },
      'GET /admin/orders': () => fail('Сначала смените временный пароль.', 403, 'password_change_required'),
    })
    openAt('/admin/orders')
    expect(await title()).toBeInTheDocument()
  })

  it('курьера не касается: адрес смены пароля ведёт в его панель, ссылки там нет', async () => {
    const calls = mockApi({ 'GET /auth/me': { user: { ...admin, type: 'Courier' }, permissions: [], mustChangePassword: false } })
    openAt('/change-password')
    await vi.waitFor(() => expect(calls.some((c) => c.url.startsWith('/courier'))).toBe(true))
    expect(screen.queryByRole('heading', { name: 'Смена пароля' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Сменить пароль' })).not.toBeInTheDocument()
  })

  it('из панели сотрудника открывается добровольно, есть «Назад»', async () => {
    server(() => ({}), false)
    openAt('/admin/orders')
    await userEvent.click(await screen.findByRole('link', { name: 'Сменить пароль' }))
    expect(await title()).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Назад' })).toHaveAttribute('href', '/admin')
    expect(field('Текущий пароль')).toBeInTheDocument()
  })

  it('выход с этой страницы ведёт на вход', async () => {
    const { calls } = server()
    openAt('/change-password')
    await title()
    await userEvent.click(screen.getByRole('button', { name: 'Выйти' }))
    expect(await screen.findByRole('button', { name: 'Войти' })).toBeInTheDocument()
    expect(calls.some((c) => c.url === '/auth/logout')).toBe(true)
  })

  it('страница переведена', async () => {
    localStorage.setItem('wk_lang', 'tg')
    server()
    openAt('/change-password')
    expect(await screen.findByRole('heading', { name: 'Ивази парол' })).toBeInTheDocument()
    expect(screen.getByLabelText('Пароли ҷорӣ (муваққатӣ)')).toBeInTheDocument()
    expect(screen.getAllByRole('button', { name: 'Нишон додан' })).toHaveLength(3)
  })
})
