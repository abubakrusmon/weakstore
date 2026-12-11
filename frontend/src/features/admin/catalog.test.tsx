import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { tokenStore } from '@/shared/api/client'
import { fail, mockApi, openAt } from './testUtils'

const perms = { permissions: ['products.view', 'products.import', 'categories.manage'] }
const categories = [
  { id: 'c1', parentId: null, name: 'Смартфоны', slug: 'phones', sortOrder: 1 },
  { id: 'c2', parentId: 'c1', name: 'Кнопочные', slug: 'simple', sortOrder: 1 },
]
const result = { applied: false, rows: 2, productsCreated: 1, variantsCreated: 1, variantsUpdated: 0, unchanged: 0, errors: [] as unknown[] }

beforeEach(() => { vi.spyOn(window, 'confirm').mockReturnValue(true) })
afterEach(() => { vi.restoreAllMocks(); tokenStore.set(null); localStorage.clear() })

describe('каталог в панели', () => {
  it('категории: создание, удаление и ошибка', async () => {
    const calls = mockApi({
      'GET /store/categories': categories, 'GET /store/brands': [],
      'POST /admin/categories': {}, 'DELETE /admin/categories/c1': () => fail('Сначала перенесите или удалите подкатегории.', 409),
    }, perms)
    openAt('/admin/categories')
    await userEvent.click(await screen.findByRole('button', { name: 'Удалить: Смартфоны' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('подкатегории')
    await userEvent.click(screen.getByRole('button', { name: 'Добавить категорию' }))
    await userEvent.type(screen.getByLabelText('Название категории'), 'Чехлы')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'POST' && c.url === '/admin/categories')?.body).toEqual({ name: 'Чехлы', slug: 'chehly', parentId: null, sortOrder: 0 }))
  })

  it('бренды и характеристики: добавление', async () => {
    const calls = mockApi({
      'GET /store/categories': categories, 'GET /store/brands': [{ id: 'b1', name: 'Acme' }], 'POST /admin/brands': {},
      'GET /admin/categories/c1/attributes': [{ id: 'd1', categoryId: 'c1', code: 'color', name: 'Цвет', type: 'Text', unit: null, isFilterable: true, isComparable: true, sortOrder: 1, options: [] }],
      'POST /admin/categories/c1/attributes': {}, 'DELETE /admin/attributes/d1': {},
    }, perms)
    openAt('/admin/categories')
    expect(await screen.findByText('Acme')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Добавить бренд' }))
    await userEvent.type(screen.getByLabelText('Название бренда'), 'Nova')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'POST' && c.url === '/admin/brands')?.body).toEqual({ name: 'Nova' }))

    await userEvent.click(await screen.findByRole('button', { name: 'Характеристики: Смартфоны' }))
    const panel = await screen.findByRole('region', { name: 'Характеристики: Смартфоны' })
    await userEvent.click(await within(panel).findByRole('button', { name: 'Удалить: Цвет' }))
    await vi.waitFor(() => expect(calls.some((c) => c.method === 'DELETE' && c.url === '/admin/attributes/d1')).toBe(true))
    await userEvent.click(within(panel).getByRole('button', { name: 'Добавить характеристику' }))
    await userEvent.type(screen.getByLabelText('Название характеристики'), 'Память')
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }))
    await vi.waitFor(() => expect(calls.find((c) => c.method === 'POST' && c.url === '/admin/categories/c1/attributes')?.body).toMatchObject({ name: 'Память', code: 'pamyat', type: 'Text' }))
  })

  it('импорт: сначала предпросмотр, потом применение', async () => {
    const calls = mockApi({
      'POST /admin/products/import?apply=false': result,
      'POST /admin/products/import?apply=true': { ...result, applied: true },
    }, perms)
    openAt('/admin/products/import')
    await userEvent.upload(await screen.findByLabelText('Файл с товарами'), new File(['sku'], 'a.csv', { type: 'text/csv' }))
    expect(await screen.findByText('Предпросмотр: изменения ещё не сохранены.')).toBeInTheDocument()
    expect(calls.some((c) => c.url.includes('apply=true'))).toBe(false)
    await userEvent.click(screen.getByRole('button', { name: 'Применить' }))
    expect(await screen.findByText('Импорт выполнен.')).toBeInTheDocument()
  })

  it('импорт: ошибки по строкам не дают применить', async () => {
    mockApi({ 'POST /admin/products/import': { ...result, errors: [{ row: 3, column: 'price', message: 'Не число.' }] } }, perms)
    openAt('/admin/products/import')
    await userEvent.upload(await screen.findByLabelText('Файл с товарами'), new File(['sku'], 'a.csv', { type: 'text/csv' }))
    expect(await screen.findByText('Не число.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Применить' })).not.toBeInTheDocument()
  })
})
