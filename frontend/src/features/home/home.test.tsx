import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useLocation, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const cats = [
  { id: 'c1', parentId: null, name: 'Смартфоны', slug: 'phones', sortOrder: 1 },
  { id: 'c2', parentId: null, name: 'Аксессуары', slug: 'accessories', sortOrder: 2 },
  { id: 'c3', parentId: 'c1', name: 'iPhone', slug: 'iphone', sortOrder: 1 },
]
const item = (n: number, extra = {}) => ({ id: `p${n}`, name: `Телефон ${n}`, slug: `phone-${n}`, image: null, priceFrom: 50000, oldPriceFrom: null, inStock: true, ...extra })

const me = { id: 'u1', name: 'Али', email: null, phone: '+79000000000', type: 'Customer', mustChangePassword: false, twoFactorEnabled: false }
let guest = false
const calls: string[] = []
beforeEach(() => {
  guest = false
  calls.length = 0
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const url = String(input)
    calls.push(url)
    if (url.includes('/auth/refresh')) return guest ? json({}, 401) : json({ accessToken: 't' })
    if (url.includes('/auth/me')) return json({ user: me, permissions: [] })
    if (url.includes('/store/categories')) return json(cats)
    if (url.includes('search=')) return json({ items: [item(1)], total: 1, page: 1, pageSize: 4 })
    if (url.includes('/store/products')) return json({ items: [item(1, { oldPriceFrom: 62500 }), item(2, { inStock: false })], total: 2, page: 1, pageSize: 5 })
    return json({}, 404)
  })
})
afterEach(() => vi.restoreAllMocks())

const Where = () => <output data-testid="loc">{useLocation().pathname + useLocation().search}</output>
const Tree = () => <>{useRoutes(routes)}<Where /></>
const open = (path = '/') => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)

describe('главная', () => {
  it('показывает категории верхнего уровня и бесплатную доставку, без товаров', async () => {
    open()
    const cs = await screen.findByRole('heading', { name: 'Категории' })
    const section = cs.closest('section')!
    expect(await within(section).findByText('Смартфоны')).toBeInTheDocument()
    expect(within(section).queryByText('iPhone')).not.toBeInTheDocument()
    expect(screen.getByText('Бесплатная доставка')).toBeInTheDocument()
    expect(calls.some((u) => u.includes('/store/products'))).toBe(false)
  })

  it('есть блок «Почему WeakStore» и подвал', async () => {
    open()
    expect(await screen.findByRole('heading', { name: 'Почему WeakStore' })).toBeInTheDocument()
    expect(screen.getByText('Твой стиль.', { exact: false })).toBeInTheDocument()
  })

  it('при ошибке API показывает сообщение, а не падает', async () => {
    vi.mocked(globalThis.fetch).mockImplementation(async (input) => {
      const u = String(input)
      if (u.includes('/auth/refresh')) return json({ accessToken: 't' })
      if (u.includes('/auth/me')) return json({ user: me, permissions: [] })
      return json({}, 500)
    })
    open()
    expect((await screen.findAllByRole('alert', {}, { timeout: 4000 })).length).toBeGreaterThan(0)
  })
})

describe('шапка', () => {
  it('поиск показывает подсказки и открывает каталог по Enter', async () => {
    open()
    await userEvent.click(await screen.findByRole('button', { name: 'Поиск' }))
    await userEvent.type(screen.getByLabelText('Поиск по каталогу'), 'айф')
    expect(await screen.findByRole('link', { name: /Телефон 1/ }, { timeout: 3000 })).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Поиск по каталогу'), '{Enter}')
    expect(screen.getByTestId('loc')).toHaveTextContent('/catalog?q=%D0%B0%D0%B9%D1%84')
  })

  it('мобильное меню открывается и закрывается при переходе', async () => {
    open()
    const burger = await screen.findByRole('button', { name: 'Меню' })
    expect(burger).toHaveAttribute('aria-expanded', 'false')
    await userEvent.click(burger)
    const menu = screen.getByRole('navigation', { name: 'Мобильное меню' })
    await userEvent.click(within(menu).getByRole('link', { name: 'Каталог' }))
    expect(screen.getByTestId('loc')).toHaveTextContent('/catalog')
    expect(screen.queryByRole('navigation', { name: 'Мобильное меню' })).not.toBeInTheDocument()
  })

  it('гость видит «Войти»', async () => {
    guest = true
    open()
    expect((await screen.findAllByRole('link', { name: 'Войти' })).length).toBeGreaterThan(0)
  })

  it('гость видит только короткую витрину, без каталога и товаров', async () => {
    guest = true
    open()
    expect(await screen.findByRole('heading', { name: /Технологии/ })).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: 'Зарегистрироваться' })[0]).toHaveAttribute('href', '/register')
    expect(screen.queryByRole('link', { name: 'Каталог' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Поиск' })).not.toBeInTheDocument()
    expect(calls.some((u) => u.includes('/store/products'))).toBe(false)
  })

  it('гость не попадает в каталог: его отправляют на вход', async () => {
    guest = true
    open('/catalog')
    expect(await screen.findByTestId('loc')).toBeInTheDocument()
    await screen.findByRole('heading', { name: /Вход/i })
    expect(screen.getByTestId('loc')).toHaveTextContent('/login')
  })

  it('переключатель темы ставит data-theme и запоминает выбор', async () => {
    open()
    await userEvent.click(await screen.findByRole('button', { name: 'Включить тёмную тему' }))
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')
    expect(localStorage.getItem('wk_theme')).toBe('dark')
    await userEvent.click(screen.getByRole('button', { name: 'Включить светлую тему' }))
    expect(document.documentElement.getAttribute('data-theme')).toBeNull()
    localStorage.removeItem('wk_theme')
  })

  it('переключатель языка: английский и таджикский, выбор запоминается', async () => {
    guest = true
    open()
    await userEvent.click(await screen.findByRole('button', { name: 'Язык' }))
    await userEvent.click(screen.getByRole('option', { name: /English/ }))
    expect(await screen.findByRole('heading', { name: /Technology/ })).toBeInTheDocument()
    expect(localStorage.getItem('wk_lang')).toBe('en')
    await userEvent.click(screen.getByRole('button', { name: 'Language' }))
    await userEvent.click(screen.getByRole('option', { name: /Тоҷикӣ/ }))
    expect(await screen.findByRole('heading', { name: /Технологияҳо/ })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Забон' }))
    await userEvent.click(screen.getByRole('option', { name: /Русский/ }))
    expect(await screen.findByRole('heading', { name: /Технологии/ })).toBeInTheDocument()
    localStorage.removeItem('wk_lang')
  }, 20000)
})
