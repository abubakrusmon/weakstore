import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'
import { tokenStore } from '@/shared/api/client'

const json = (status: number, body?: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const user = (type: string) => ({ id: '1', name: 'Али', email: null, phone: '+79000000000', type, mustChangePassword: false, twoFactorEnabled: false })
const authOk = (type: string) => ({ accessToken: 't', accessTokenExpiresAt: null, refreshToken: null, user: user(type), requiresTwoFactor: false, challengeToken: null, twoFactorSetupRequired: false })

let routesMap: Record<string, (body: any) => Response> // eslint-disable-line @typescript-eslint/no-explicit-any

beforeEach(() => {
  routesMap = {}
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input).replace('/api', '')
    const h = routesMap[url]
    if (!h) return json(401)
    return h(init?.body ? JSON.parse(String(init.body)) : undefined)
  })
})
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

const Tree = () => useRoutes(routes)
const open = (path: string) => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)

describe('вход', () => {
  it('покупатель входит по паролю и попадает на главную', async () => {
    routesMap['/auth/login'] = () => json(200, authOk('Customer'))
    routesMap['/auth/me'] = () => json(200, { user: user('Customer'), permissions: [] })
    open('/login')
    await userEvent.type(await screen.findByLabelText('Телефон или e-mail'), '+79000000000')
    await userEvent.type(screen.getByLabelText('Пароль'), 'secret123')
    await userEvent.click(screen.getByRole('button', { name: 'Войти' }))
    expect(await screen.findByRole('heading', { name: 'Категории' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Профиль: Али/ })).toBeInTheDocument()
  })

  it('курьер попадает в панель курьера', async () => {
    routesMap['/auth/login'] = () => json(200, authOk('Courier'))
    routesMap['/auth/me'] = () => json(200, { user: user('Courier'), permissions: [] })
    open('/login')
    await userEvent.type(await screen.findByLabelText('Телефон или e-mail'), 'c@x.ru')
    await userEvent.type(screen.getByLabelText('Пароль'), 'secret123')
    await userEvent.click(screen.getByRole('button', { name: 'Войти' }))
    expect(await screen.findByRole('heading', { name: 'Заказы' })).toBeInTheDocument()
  })

  it('показывает ошибку сервера при неверном пароле', async () => {
    routesMap['/auth/login'] = () => json(401, { title: 'Unauthorized', detail: 'Неверный логин или пароль' })
    open('/login')
    await userEvent.type(await screen.findByLabelText('Телефон или e-mail'), 'a@b.ru')
    await userEvent.type(screen.getByLabelText('Пароль'), 'wrong')
    await userEvent.click(screen.getByRole('button', { name: 'Войти' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Неверный логин или пароль')
  })

  it('сотрудник с 2FA: после пароля просят код', async () => {
    routesMap['/auth/login'] = () => json(200, { ...authOk('Admin'), accessToken: null, user: null, requiresTwoFactor: true, challengeToken: 'ch1' })
    routesMap['/auth/2fa/verify'] = (b) => (b.challengeToken === 'ch1' && b.code === '123456' ? json(200, authOk('Admin')) : json(400, { detail: 'Неверный код' }))
    routesMap['/auth/me'] = () => json(200, { user: user('Admin'), permissions: ['orders.view'] })
    open('/login')
    await userEvent.type(await screen.findByLabelText('Телефон или e-mail'), 'admin@x.ru')
    await userEvent.type(screen.getByLabelText('Пароль'), 'secret123')
    await userEvent.click(screen.getByRole('button', { name: 'Войти' }))
    await userEvent.type(await screen.findByLabelText('Код'), '123456')
    await userEvent.click(screen.getByRole('button', { name: 'Подтвердить' }))
    expect(await screen.findByRole('heading', { name: /Здравствуйте/ })).toBeInTheDocument()
  })

  it('вход по SMS: отправка кода и подтверждение', async () => {
    routesMap['/auth/otp/send'] = (b) => { expect(b.phone).toBe('+992900112233'); return json(200, { resendAfterSeconds: 60, expiresInSeconds: 300 }) }
    routesMap['/auth/otp/verify'] = () => json(200, authOk('Customer'))
    routesMap['/auth/me'] = () => json(200, { user: user('Customer'), permissions: [] })
    open('/login')
    await userEvent.click(await screen.findByRole('tab', { name: 'По SMS' }))
    await userEvent.type(screen.getByLabelText('Телефон'), '900112233')
    await userEvent.click(screen.getByRole('button', { name: 'Получить код' }))
    await userEvent.type(await screen.findByLabelText('Код из SMS'), '123456')
    await userEvent.click(screen.getByRole('button', { name: 'Войти' }))
    expect(await screen.findByRole('heading', { name: 'Категории' })).toBeInTheDocument()
  })
})

describe('сессия и доступ', () => {
  it('восстанавливает сессию по refresh-cookie', async () => {
    routesMap['/auth/refresh'] = () => json(200, { accessToken: 'new' })
    routesMap['/auth/me'] = () => json(200, { user: user('SuperAdmin'), permissions: [] })
    open('/superadmin')
    expect(await screen.findByRole('heading', { name: /Здравствуйте/ })).toBeInTheDocument()
  })

  it('покупателя не пускает в админку', async () => {
    routesMap['/auth/refresh'] = () => json(200, { accessToken: 'new' })
    routesMap['/auth/me'] = () => json(200, { user: user('Customer'), permissions: [] })
    open('/admin')
    expect(await screen.findByRole('heading', { name: 'Категории' })).toBeInTheDocument()
  })
})

describe('регистрация и сброс пароля', () => {
  const fill = async (phone: string, rep = 'password1') => {
    await userEvent.type(await screen.findByLabelText('Имя'), 'Али')
    await userEvent.type(screen.getByLabelText('Телефон'), phone)
    await userEvent.type(screen.getByLabelText('E-mail'), 'a@b.ru')
    await userEvent.type(screen.getByLabelText('Пароль'), 'password1')
    await userEvent.type(screen.getByLabelText('Повторите пароль'), rep)
    await userEvent.click(screen.getByRole('button', { name: 'Создать аккаунт' }))
  }

  it('проверяет совпадение паролей на клиенте', async () => {
    open('/register')
    await fill('900000000', 'password2')
    expect(await screen.findByText('Пароли не совпадают')).toBeInTheDocument()
  })

  it('телефон — ровно 9 цифр после +992', async () => {
    open('/register')
    await fill('90000000')
    expect(await screen.findByText(/9 цифр/)).toBeInTheDocument()
  })

  it('регистрирует и просит подтвердить e-mail кодом', async () => {
    const withEmail = { ...user('Customer'), phone: '+992900000000', email: 'a@b.ru', emailConfirmed: false }
    routesMap['/auth/register'] = (b) => { expect(b.phone).toBe('+992900000000'); expect(b.email).toBe('a@b.ru'); return json(200, { ...authOk('Customer'), user: withEmail }) }
    routesMap['/auth/me'] = () => json(200, { user: withEmail, permissions: [] })
    routesMap['/auth/email/send-code'] = () => json(200, { email: 'a@b.ru', resendAfterSeconds: 60, expiresInSeconds: 600 })
    open('/register')
    await fill('900000000')
    expect(await screen.findByRole('heading', { name: 'Подтвердите e-mail' })).toBeInTheDocument()
  })

  it('сброс пароля: код уходит на почту и открывается ввод кода', async () => {
    routesMap['/auth/password/forgot'] = () => json(204)
    open('/forgot-password')
    await userEvent.type(await screen.findByLabelText('E-mail'), 'a@b.ru')
    await userEvent.click(screen.getByRole('button', { name: 'Отправить код' }))
    expect(await screen.findByLabelText('Код из письма')).toBeInTheDocument()
  })

  it('сначала проверяет код и только потом даёт задать пароль', async () => {
    routesMap['/auth/password/verify-code'] = (b) => (b.code === '123456' ? json(204) : json(400, { detail: 'Неверный или просроченный код.', code: 'reset_invalid' }))
    routesMap['/auth/password/reset'] = (b) => { expect(b.email).toBe('a@b.ru'); expect(b.code).toBe('123456'); return json(204) }
    open('/reset-password?email=a%40b.ru')
    const input = await screen.findByLabelText('Код из письма')
    expect(screen.queryByLabelText('Новый пароль')).not.toBeInTheDocument()

    await userEvent.type(input, '000000')
    await userEvent.click(screen.getByRole('button', { name: 'Проверить код' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Неверный или просроченный код.')
    expect(screen.queryByLabelText('Новый пароль')).not.toBeInTheDocument()

    await userEvent.clear(input)
    await userEvent.type(input, '123456')
    await userEvent.click(screen.getByRole('button', { name: 'Проверить код' }))
    await userEvent.type(await screen.findByLabelText('Новый пароль'), 'newpass123')
    await userEvent.type(screen.getByLabelText('Повторите пароль'), 'newpass123')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    expect(await screen.findByText('Пароль изменён.')).toBeInTheDocument()
  })

  it('если код успел истечь, возвращает к вводу кода', async () => {
    routesMap['/auth/password/verify-code'] = () => json(204)
    routesMap['/auth/password/reset'] = () => json(400, { detail: 'Неверный или просроченный код.', code: 'reset_invalid' })
    open('/reset-password?email=a%40b.ru')
    await userEvent.type(await screen.findByLabelText('Код из письма'), '123456')
    await userEvent.click(screen.getByRole('button', { name: 'Проверить код' }))
    await userEvent.type(await screen.findByLabelText('Новый пароль'), 'newpass123')
    await userEvent.type(screen.getByLabelText('Повторите пароль'), 'newpass123')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    expect(await screen.findByLabelText('Код из письма')).toHaveValue('')
    expect(screen.getByRole('alert')).toHaveTextContent('Неверный или просроченный код.')
  })
})

describe('подтверждение e-mail', () => {
  const withEmail = (confirmed: boolean) => ({ ...user('Customer'), email: 'a@b.ru', emailConfirmed: confirmed })

  it('отправляет код и подтверждает его', async () => {
    let sent = 0
    routesMap['/auth/me'] = () => json(200, { user: withEmail(false), permissions: [] })
    routesMap['/auth/email/send-code'] = () => { sent++; return json(200, { email: 'a@b.ru', resendAfterSeconds: 60, expiresInSeconds: 600 }) }
    routesMap['/auth/email/confirm'] = (b) => { expect(b.code).toBe('123456'); return json(200, withEmail(true)) }
    routesMap['/auth/refresh'] = () => json(200, { accessToken: 'new' })
    open('/confirm-email')
    const input = await screen.findByLabelText('Код из письма')
    await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('a@b.ru'))
    expect(sent).toBe(1)
    await userEvent.type(input, '12ab3456')
    expect(input).toHaveValue('123456')
    await userEvent.click(screen.getByRole('button', { name: 'Подтвердить' }))
    expect(await screen.findByRole('heading', { name: 'E-mail подтверждён' })).toBeInTheDocument()
  })

  it('неверный код показывает ошибку', async () => {
    routesMap['/auth/me'] = () => json(200, { user: withEmail(false), permissions: [] })
    routesMap['/auth/email/send-code'] = () => json(200, { email: 'a@b.ru', resendAfterSeconds: 60, expiresInSeconds: 600 })
    routesMap['/auth/email/confirm'] = () => json(400, { title: 'Неверный код', code: 'email_code_invalid' })
    routesMap['/auth/refresh'] = () => json(200, { accessToken: 'new' })
    open('/confirm-email')
    await userEvent.type(await screen.findByLabelText('Код из письма'), '000000')
    await userEvent.click(screen.getByRole('button', { name: 'Подтвердить' }))
    expect(await screen.findByRole('alert')).toBeInTheDocument()
  })
})
