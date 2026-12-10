import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useLocation, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'
import { pageList, parseParams, toQuery, toSearchParams } from './catalogParams'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const cats = [
  { id: 'c1', parentId: null, name: 'Смартфоны', slug: 'phones', sortOrder: 1 },
  { id: 'c2', parentId: null, name: 'Аксессуары', slug: 'accessories', sortOrder: 2 },
]
const item = (n: number) => ({ id: `p${n}`, name: `Товар ${n}`, slug: `t-${n}`, image: null, priceFrom: 1000 * n, oldPriceFrom: null, inStock: true })

let productUrls: string[] = []
let total = 30
let empty = false
const me = { id: 'u1', name: 'Али', email: null, phone: '+79000000000', type: 'Customer', mustChangePassword: false, twoFactorEnabled: false }
beforeEach(() => {
  productUrls = []; total = 30; empty = false
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const url = String(input)
    if (url.includes('/auth/refresh')) return json({ accessToken: 't' })
    if (url.includes('/auth/me')) return json({ user: me, permissions: [] })
    if (url.includes('/store/categories')) return json(cats)
    if (url.includes('/store/products')) {
      productUrls.push(url)
      return json(empty ? { items: [], total: 0, page: 1, pageSize: 12 } : { items: [item(1), item(2)], total, page: 1, pageSize: 12 })
    }
    return json({}, 404)
  })
})
afterEach(() => vi.restoreAllMocks())

const Where = () => <output data-testid="loc">{useLocation().pathname + useLocation().search}</output>
const Tree = () => <>{useRoutes(routes)}<Where /></>
const open = (path: string) => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)
const last = () => productUrls[productUrls.length - 1]

describe('параметры каталога', () => {
  it('разбирает и собирает URL', () => {
    const p = parseParams(new URLSearchParams('cat=phones&sort=price_desc&min=100&max=abc&stock=1&page=3'))
    expect(p).toMatchObject({ cat: 'phones', sort: 'price_desc', min: '100', max: '', stock: true, page: 3 })
    expect(toSearchParams(p).toString()).toBe('cat=phones&sort=price_desc&min=100&stock=1&page=3')
  })
  it('мусор в параметрах заменяется значениями по умолчанию', () => {
    expect(parseParams(new URLSearchParams('sort=hack&page=-5'))).toMatchObject({ sort: 'new', page: 1 })
  })
  it('toQuery не отправляет пустое', () => {
    expect(toQuery(parseParams(new URLSearchParams('')))).toEqual({ pageSize: 12, page: 1 })
  })
  it('pageList сокращает длинные списки', () => {
    expect(pageList(1, 5)).toEqual([1, 2, 3, 4, 5])
    expect(pageList(6, 20)).toEqual([1, '…', 5, 6, 7, '…', 20])
    expect(pageList(1, 20)).toEqual([1, 2, '…', 20])
  })
})

describe('страница каталога', () => {
  it('показывает товары и число найденных', async () => {
    open('/catalog')
    expect(await screen.findByText('Товар 1')).toBeInTheDocument()
    expect(screen.getByText('30 товаров')).toBeInTheDocument()
  })

  it('категория из URL уходит в запрос и меняет заголовок', async () => {
    open('/catalog?cat=phones')
    expect(await screen.findByRole('heading', { name: 'Смартфоны' })).toBeInTheDocument()
    expect(last()).toContain('categorySlug=phones')
  })

  it('поиск из URL: заголовок и параметр search', async () => {
    open('/catalog?q=айфон')
    expect(await screen.findByRole('heading', { name: 'Поиск: айфон' })).toBeInTheDocument()
    expect(last()).toContain('search=%D0%B0%D0%B9%D1%84%D0%BE%D0%BD')
  })

  it('смена категории и сортировки обновляет URL и сбрасывает страницу', async () => {
    open('/catalog?page=2')
    await screen.findByText('Товар 1')
    await userEvent.click(within(screen.getByRole('group', { name: 'Категории' })).getByRole('button', { name: 'Аксессуары' }))
    expect(screen.getByTestId('loc')).toHaveTextContent('/catalog?cat=accessories')
    await userEvent.click(within(screen.getByRole('group', { name: 'Сортировка' })).getByRole('button', { name: 'Дешевле' }))
    expect(screen.getByTestId('loc')).toHaveTextContent('/catalog?cat=accessories&sort=price_asc')
    await vi.waitFor(() => expect(last()).toContain('sort=price_asc'))
  })

  it('фильтры цены и наличия попадают в запрос', async () => {
    open('/catalog')
    await screen.findByText('Товар 1')
    await userEvent.type(screen.getByPlaceholderText('от'), '5000')
    await userEvent.type(screen.getByPlaceholderText('до'), '90000')
    await userEvent.click(screen.getByRole('button', { name: 'Применить' }))
    await userEvent.click(screen.getByLabelText('Только в наличии'))
    await vi.waitFor(() => {
      expect(last()).toContain('minPrice=5000')
      expect(last()).toContain('maxPrice=90000')
      expect(last()).toContain('inStockOnly=true')
    })
    await userEvent.click(screen.getByRole('button', { name: 'Сбросить фильтры' }))
    expect(screen.getByTestId('loc')).toHaveTextContent(/^\/catalog$/)
  })

  it('лента догружает следующую страницу по кнопке «Показать ещё»', async () => {
    open('/catalog')
    await screen.findByText('Товар 1')
    await userEvent.click(screen.getByRole('button', { name: 'Показать ещё' }))
    await vi.waitFor(() => expect(last()).toContain('page=2'))
  })

  it('пустой результат показывает подсказку', async () => {
    empty = true
    open('/catalog?q=zzz')
    expect(await screen.findByText(/Ничего не найдено/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Сбросить всё' })).toBeInTheDocument()
  })

  it('ошибка сервера не роняет страницу', async () => {
    vi.mocked(globalThis.fetch).mockImplementation(async (input) => {
      const u = String(input)
      if (u.includes('/auth/refresh')) return json({ accessToken: 't' })
      if (u.includes('/auth/me')) return json({ user: me, permissions: [] })
      return json({}, 500)
    })
    open('/catalog')
    expect((await screen.findAllByRole('alert', {}, { timeout: 4000 })).length).toBeGreaterThan(0)
  })
})
