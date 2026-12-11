import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { tokenStore } from '@/shared/api/client'
import { fail, mockApi, openAt } from './testUtils'

const perms = { permissions: ['banners.manage', 'discounts.manage', 'pages.manage', 'templates.manage', 'products.view'] }
const banner = { id: 'b1', title: 'Весна', imageUrl: '/img/a.jpg', linkUrl: null, sortOrder: 1, isActive: true, startsAt: null, endsAt: null }

beforeEach(() => { vi.spyOn(window, 'confirm').mockReturnValue(true) })
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

describe('маркетинг и контент', () => {
  it('баннеры: список, создание, удаление', async () => {
    const calls = mockApi({ 'GET /admin/banners': [banner], 'POST /admin/banners': banner, 'DELETE /admin/banners/b1': {} }, perms)
    openAt('/admin/banners')
    expect(await screen.findByText('Весна')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Добавить баннер' }))
    await userEvent.type(screen.getByLabelText('Заголовок'), 'Лето')
    await userEvent.type(screen.getByLabelText('Адрес картинки'), '/img/b.jpg')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'POST' && c.url === '/admin/banners')?.body).toMatchObject({ title: 'Лето', imageUrl: '/img/b.jpg', isActive: true }))
    await userEvent.click(await screen.findByRole('button', { name: 'Удалить: Весна' }))
    await vi.waitFor(() => expect(calls.some((c) => c.method === 'DELETE' && c.url === '/admin/banners/b1')).toBe(true))
  })

  it('баннеры: ошибка сервера в форме', async () => {
    mockApi({ 'GET /admin/banners': [], 'POST /admin/banners': () => fail('Дата окончания раньше даты начала.') }, perms)
    openAt('/admin/banners')
    await userEvent.click(await screen.findByRole('button', { name: 'Добавить баннер' }))
    await userEvent.type(screen.getByLabelText('Заголовок'), 'Лето')
    await userEvent.type(screen.getByLabelText('Адрес картинки'), '/img/b.jpg')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Дата окончания раньше даты начала.')
  })

  it('подборки: товар добавляется поиском', async () => {
    const calls = mockApi({
      'GET /admin/collections': [], 'POST /admin/collections': {},
      'GET /admin/products': { items: [{ id: 'p1', name: 'Чехол' }], total: 1, page: 1, pageSize: 20 },
    }, perms)
    openAt('/admin/collections')
    await userEvent.click(await screen.findByRole('button', { name: 'Добавить подборку' }))
    await userEvent.type(screen.getByLabelText('Заголовок'), 'Хиты')
    await userEvent.type(screen.getByLabelText('Адрес страницы (slug)'), 'hits')
    await userEvent.type(screen.getByRole('textbox', { name: 'Найти товар' }), 'чех')
    await userEvent.click(screen.getByRole('button', { name: 'Найти товар' }))
    await userEvent.click(await screen.findByRole('button', { name: 'Добавить: Чехол' }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'POST' && c.url === '/admin/collections')?.body).toMatchObject({ slug: 'hits', productIds: ['p1'] }))
  })

  it('подборки: ошибка списка', async () => {
    mockApi({ 'GET /admin/collections': () => fail('Нет доступа.', 403) }, perms)
    openAt('/admin/collections')
    expect(await screen.findByRole('alert')).toHaveTextContent('Нет доступа.')
  })

  it('скидки: проверка процента и создание по категории', async () => {
    const calls = mockApi({
      'GET /admin/discounts': [], 'POST /admin/discounts': {},
      'GET /store/categories': [{ id: 'c1', parentId: null, name: 'Смартфоны', slug: 'phones', sortOrder: 1 }],
    }, perms)
    openAt('/admin/discounts')
    await userEvent.click(await screen.findByRole('button', { name: 'Добавить скидку' }))
    await userEvent.type(screen.getByLabelText('Название'), 'Лето')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Скидка — больше 0')
    await userEvent.type(screen.getByLabelText('Скидка, %'), '10')
    await userEvent.click(await screen.findByRole('checkbox', { name: 'Смартфоны' }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'POST' && c.url === '/admin/discounts')?.body).toMatchObject({ name: 'Лето', percent: 10, categoryIds: ['c1'], productIds: [] }))
  })

  it('страницы: правка дочитывает текст, ошибка сервера видна', async () => {
    const item = { id: 's1', slug: 'privacy', title: 'Политика', isPublished: true, updatedAt: '2026-12-01T10:00:00Z' }
    const calls = mockApi({ 'GET /admin/pages': [item], 'GET /admin/pages/s1': { ...item, body: 'Старый текст' }, 'PUT /admin/pages/s1': () => fail('Страница с таким slug уже есть.', 409, 'slug_taken') }, perms)
    openAt('/admin/pages')
    await userEvent.click(await screen.findByRole('button', { name: 'Изменить: Политика' }))
    expect(await screen.findByLabelText('Текст страницы')).toHaveValue('Старый текст')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('slug уже есть')
    expect(calls.find((c) => c.method === 'PUT')?.body).toMatchObject({ slug: 'privacy', body: 'Старый текст' })
  })

  it('шаблоны: сохранение и ошибка подстановки', async () => {
    const tpl = { key: 'order_placed', channel: 'Sms', description: 'Заказ оформлен', title: 'WeakStore', body: 'Заказ №{number}', defaultTitle: '', defaultBody: '', isCustomized: false, placeholders: ['number'], required: [], updatedAt: null }
    const calls = mockApi({ 'GET /admin/notification-templates': [tpl], 'PUT /admin/notification-templates/order_placed/Sms': () => fail('Подстановка здесь недоступна.') }, perms)
    openAt('/admin/templates')
    await userEvent.click(await screen.findByRole('button', { name: 'Изменить: Заказ оформлен, SMS' }))
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('недоступна')
    expect(calls.some((c) => c.method === 'PUT')).toBe(true)
  })

  it('страница на витрине не исполняет разметку из текста', async () => {
    mockApi({
      'GET /store/pages': [{ slug: 'privacy', title: 'Политика' }],
      'GET /store/pages/privacy': { slug: 'privacy', title: 'Политика', body: '# Раздел\n<img src=x onerror=alert(1)>\n\n- [плохая](javascript:alert(1))\n- [хорошая](https://example.com)', updatedAt: '2026-12-01T00:00:00Z' },
    }, { type: 'Customer' })
    openAt('/pages/privacy')
    const article = await screen.findByRole('article')
    expect(await within(article).findByRole('heading', { name: 'Раздел' })).toBeInTheDocument()
    expect(within(article).getByText(/<img src=x/)).toBeInTheDocument()
    expect(article.querySelector('img')).toBeNull()
    expect(within(article).queryByRole('link', { name: 'плохая' })).not.toBeInTheDocument()
    expect(within(article).getByRole('link', { name: 'хорошая' })).toHaveAttribute('href', 'https://example.com')
    expect(await screen.findByRole('link', { name: 'Политика' })).toHaveAttribute('href', '/pages/privacy')
  })

  it('страницы на витрине: не найдена', async () => {
    mockApi({ 'GET /store/pages/none': () => fail('Страница не найдена.', 404) }, { type: 'Customer' })
    openAt('/pages/none')
    expect(await screen.findByRole('alert')).toHaveTextContent('Страница не найдена')
  })
})
