import type { ProductQuery } from './catalogApi'

export type SortKey = 'new' | 'price_asc' | 'price_desc'
export const PAGE_SIZE = 12

export interface CatalogParams {
  cat: string; q: string; sort: SortKey; min: string; max: string; stock: boolean; page: number
}

export const sorts: { key: SortKey; label: string }[] = [
  { key: 'new', label: 'Новинки' },
  { key: 'price_asc', label: 'Дешевле' },
  { key: 'price_desc', label: 'Дороже' },
]

const num = (v: string | null) => (v && /^\d+$/.test(v) ? v : '')

export function parseParams(sp: URLSearchParams): CatalogParams {
  const sort = sp.get('sort')
  const page = Number(sp.get('page'))
  return {
    cat: sp.get('cat') ?? '',
    q: sp.get('q') ?? '',
    sort: sort === 'price_asc' || sort === 'price_desc' ? sort : 'new',
    min: num(sp.get('min')),
    max: num(sp.get('max')),
    stock: sp.get('stock') === '1',
    page: Number.isInteger(page) && page > 1 ? page : 1,
  }
}

export function toSearchParams(p: Partial<CatalogParams>): URLSearchParams {
  const sp = new URLSearchParams()
  if (p.cat) sp.set('cat', p.cat)
  if (p.q) sp.set('q', p.q)
  if (p.sort && p.sort !== 'new') sp.set('sort', p.sort)
  if (p.min) sp.set('min', p.min)
  if (p.max) sp.set('max', p.max)
  if (p.stock) sp.set('stock', '1')
  if (p.page && p.page > 1) sp.set('page', String(p.page))
  return sp
}

export function toQuery(p: CatalogParams): ProductQuery {
  return {
    categorySlug: p.cat || undefined,
    search: p.q || undefined,
    minPrice: p.min ? Number(p.min) : undefined,
    maxPrice: p.max ? Number(p.max) : undefined,
    inStockOnly: p.stock || undefined,
    sort: p.sort === 'new' ? undefined : p.sort,
    page: p.page,
    pageSize: PAGE_SIZE,
  }
}

/** Номера страниц для пагинации: 1 … 4 5 [6] 7 8 … 20 */
export function pageList(current: number, total: number): (number | '…')[] {
  if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1)
  const out: (number | '…')[] = [1]
  const from = Math.max(2, current - 1), to = Math.min(total - 1, current + 1)
  if (from > 2) out.push('…')
  for (let i = from; i <= to; i++) out.push(i)
  if (to < total - 1) out.push('…')
  out.push(total)
  return out
}
