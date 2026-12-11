import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useRoutes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routes } from '@/app/router'
import type { Product } from './productApi'
import { defaultVariant, matchVariant, selectOption, valueInStock, warrantyText } from './variantSelect'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const variants = [
  { id: 'v1', sku: 'P-128-B', name: '128 ГБ, Чёрный', price: 30000, oldPrice: 35000, available: 4, inStock: true, options: { memory: '128 ГБ', color: 'Чёрный' } },
  { id: 'v2', sku: 'P-256-B', name: '256 ГБ, Чёрный', price: 36000, oldPrice: null, available: 2, inStock: true, options: { memory: '256 ГБ', color: 'Чёрный' } },
  { id: 'v3', sku: 'P-128-W', name: '128 ГБ, Белый', price: 30000, oldPrice: null, available: 0, inStock: false, options: { memory: '128 ГБ', color: 'Белый' } },
]
const product: Product = {
  id: 'p1', categoryId: 'c1', name: 'Смартфон WeakPhone X', slug: 'phone-x', description: 'Отличный телефон.',
  images: ['/a.jpg', '/b.jpg'], variants, brandName: 'Weak', warrantyMonths: 12,
  packageContents: ['Смартфон', 'Кабель USB-C'],
  attributes: [
    { code: 'ram', name: 'Оперативная память', value: '8', unit: 'ГБ' },
    { code: 'nfc', name: 'NFC', value: 'true', unit: null },
  ],
  optionGroups: [{ name: 'memory', values: ['128 ГБ', '256 ГБ'] }, { name: 'color', values: ['Чёрный', 'Белый'] }],
}
const accessory = { id: 'a1', name: 'Защитное стекло', slug: 'glass', image: null, priceFrom: 790, oldPriceFrom: null, inStock: true }

let calls: { url: string; init?: RequestInit }[] = []
let missing = false
let notifyStatus = 200
const me = { id: 'u1', name: 'Али', email: null, phone: '+79000000000', type: 'Customer', mustChangePassword: false, twoFactorEnabled: false }
beforeEach(() => {
  calls = []; missing = false; notifyStatus = 200
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input)
    calls.push({ url, init })
    if (url.includes('/auth/refresh')) return json({ accessToken: 't' })
    if (url.includes('/auth/me')) return json({ user: me, permissions: [] })
    if (url.includes('/reviews')) return json({ rating: null, count: 0, canReview: true, items: [] })
    if (url.includes('/compatibility')) return json({ accessories: [accessory], models: [] })
    if (url.includes('/notify')) return notifyStatus === 200 ? new Response(null, { status: 204 }) : json({ title: 'Товар уже в наличии.' }, notifyStatus)
    if (url.includes('/store/cart/items')) return json({})
    if (url.includes('/store/products/')) return missing ? json({ title: 'Товар не найден.' }, 404) : json(product)
    return json({}, 404)
  })
})
afterEach(() => vi.restoreAllMocks())

const Tree = () => useRoutes(routes)
const open = (path = '/product/phone-x') => render(<MemoryRouter initialEntries={[path]}><Tree /></MemoryRouter>)
const body = (match: string) => JSON.parse(String(calls.find((c) => c.url.includes(match))!.init!.body))

describe('выбор варианта', () => {
  it('находит вариант по опциям', () => {
    expect(matchVariant(variants, { memory: '256 ГБ', color: 'Чёрный' })?.id).toBe('v2')
    expect(matchVariant(variants, { memory: '256 ГБ', color: 'Белый' })).toBeUndefined()
  })
  it('по умолчанию берёт первый вариант в наличии', () => {
    expect(defaultVariant([{ ...variants[2] }, variants[1]])?.id).toBe('v2')
    expect(defaultVariant([])).toBeUndefined()
  })
  it('если комбинации нет, подбирает ближайшую', () => {
    // выбрано 256 ГБ / Чёрный, нажали «Белый»: белого 256 нет → белый 128
    const next = selectOption(variants, { memory: '256 ГБ', color: 'Чёрный' }, 'color', 'Белый')
    expect(next).toEqual({ memory: '128 ГБ', color: 'Белый' })
  })
  it('значение недоступно, если нигде нет в наличии', () => {
    expect(valueInStock(variants, 'color', 'Белый')).toBe(false)
    expect(valueInStock(variants, 'color', 'Чёрный')).toBe(true)
  })
  it('гарантия по-русски', () => {
    expect(warrantyText(12)).toBe('1 год')
    expect(warrantyText(24)).toBe('2 года')
    expect(warrantyText(60)).toBe('5 лет')
    expect(warrantyText(6)).toBe('6 мес.')
    expect(warrantyText(0)).toBeNull()
  })
})

describe('страница товара', () => {
  it('показывает название, цену, характеристики, комплектацию и гарантию', async () => {
    open()
    expect(await screen.findByRole('heading', { level: 1, name: 'Смартфон WeakPhone X' })).toBeInTheDocument()
    expect(screen.getByText('Weak')).toBeInTheDocument()
    expect(screen.getByText(/30\s?000/)).toBeInTheDocument()
    expect(screen.getByText('−14%')).toBeInTheDocument()
    expect(screen.getByText('Оперативная память')).toBeInTheDocument()
    expect(screen.getByText('8 ГБ')).toBeInTheDocument()
    expect(screen.getByText('Да')).toBeInTheDocument()
    expect(screen.getByText('Кабель USB-C')).toBeInTheDocument()
    expect(screen.getByText('1 год')).toBeInTheDocument()
    expect(screen.getByText('P-128-B')).toBeInTheDocument()
  })

  it('смена памяти меняет цену и артикул', async () => {
    open()
    await screen.findByRole('heading', { level: 1 })
    await userEvent.click(screen.getByRole('button', { name: '256 ГБ' }))
    expect(screen.getByText('P-256-B')).toBeInTheDocument()
    expect(screen.getByText(/36\s?000/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: '256 ГБ' })).toHaveAttribute('aria-pressed', 'true')
  })

  it('нет в наличии: вместо корзины — подписка на поступление', async () => {
    open()
    await screen.findByRole('heading', { level: 1 })
    await userEvent.click(screen.getByRole('button', { name: 'Белый' }))
    expect(screen.queryByRole('button', { name: 'В корзину' })).not.toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Email для уведомления'), 'me@example.com')
    await userEvent.click(screen.getByRole('button', { name: 'Сообщить мне' }))
    expect(await screen.findByRole('status')).toHaveTextContent('me@example.com')
    expect(calls.find((c) => c.url.includes('/variants/v3/notify'))).toBeTruthy()
    expect(body('/notify')).toEqual({ email: 'me@example.com' })
  })

  it('ошибка подписки показывается', async () => {
    notifyStatus = 409
    open()
    await screen.findByRole('heading', { level: 1 })
    await userEvent.click(screen.getByRole('button', { name: 'Белый' }))
    await userEvent.type(screen.getByLabelText('Email для уведомления'), 'me@example.com')
    await userEvent.click(screen.getByRole('button', { name: 'Сообщить мне' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Товар уже в наличии.')
  })

  it('добавляет в корзину выбранное количество', async () => {
    open()
    await screen.findByRole('heading', { level: 1 })
    await userEvent.click(screen.getByRole('button', { name: 'Больше' }))
    await userEvent.click(screen.getByRole('button', { name: 'В корзину' }))
    await waitFor(() => expect(calls.some((c) => c.url.includes('/store/cart/items'))).toBe(true))
    expect(body('/store/cart/items')).toEqual({ variantId: 'v1', quantity: 2 })
    expect(await screen.findByText(/Добавлено в корзину/)).toBeInTheDocument()
  })

  it('количество ограничено остатком', async () => {
    open()
    await screen.findByRole('heading', { level: 1 })
    await userEvent.click(screen.getByRole('button', { name: '256 ГБ' })) // остаток 2
    const more = screen.getByRole('button', { name: 'Больше' })
    await userEvent.click(more)
    expect(more).toBeDisabled()
  })

  it('показывает подходящие аксессуары', async () => {
    open()
    expect(await screen.findByRole('heading', { name: 'Подходящие аксессуары' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /Защитное стекло/ })).toHaveAttribute('href', '/product/glass')
  })

  it('несуществующий товар — понятное сообщение', async () => {
    missing = true
    open('/product/nope')
    expect(await screen.findByRole('heading', { name: 'Товар не найден' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Вернуться в каталог' })).toHaveAttribute('href', '/catalog')
  })

  it('галерея переключает фото', async () => {
    open()
    await screen.findByRole('heading', { level: 1 })
    const tabs = screen.getAllByRole('tab')
    expect(tabs).toHaveLength(2)
    await userEvent.click(tabs[1])
    expect(tabs[1]).toHaveAttribute('aria-selected', 'true')
    expect(screen.getAllByRole('img').some((i) => i.getAttribute('src') === '/b.jpg' && i.getAttribute('alt') === 'Смартфон WeakPhone X')).toBe(true)
  })
})

describe('отзывы', () => {
  it('покупатель, получивший товар, отправляет оценку и текст', async () => {
    open()
    await userEvent.click(await screen.findByRole('radio', { name: 'Оценка 4' }))
    await userEvent.type(screen.getByLabelText('Текст отзыва'), 'Хороший телефон')
    await userEvent.click(screen.getByRole('button', { name: 'Оставить отзыв' }))
    await waitFor(() => expect(calls.some((c) => c.url.endsWith('/store/products/phone-x/reviews') && c.init?.method === 'POST')).toBe(true))
    const post = calls.find((c) => c.init?.method === 'POST' && c.url.includes('/reviews'))!
    expect(JSON.parse(String(post.init!.body))).toEqual({ rating: 4, text: 'Хороший телефон' })
  })

  it('без оценки отзыв не отправляется', async () => {
    open()
    await userEvent.click(await screen.findByRole('button', { name: 'Оставить отзыв' }))
    expect(await screen.findByText('Поставьте оценку от 1 до 5')).toBeInTheDocument()
    expect(calls.some((c) => c.init?.method === 'POST' && c.url.includes('/reviews'))).toBe(false)
  })
})
