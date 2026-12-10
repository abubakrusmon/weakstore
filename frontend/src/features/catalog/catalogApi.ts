import { api } from '@/shared/api/client'

export interface Category { id: string; parentId: string | null; name: string; slug: string; sortOrder: number }
export interface ProductListItem {
  id: string; name: string; slug: string; image: string | null
  priceFrom: number; oldPriceFrom: number | null; inStock: boolean
  brandId?: string | null; brandName?: string | null
}
export interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }
export interface ProductQuery {
  categorySlug?: string; search?: string; minPrice?: number; maxPrice?: number
  inStockOnly?: boolean; sort?: string; page?: number; pageSize?: number
}

const qs = (o: object) => {
  const p = new URLSearchParams()
  Object.entries(o).forEach(([k, v]) => { if (v !== undefined && v !== '' && v !== false) p.set(k, String(v)) })
  const s = p.toString()
  return s ? `?${s}` : ''
}

export const catalogApi = {
  categories: () => api<Category[]>('/store/categories'),
  products: (q: ProductQuery = {}) => api<Paged<ProductListItem>>(`/store/products${qs(q)}`),
}
