import { api, apiUpload, download } from '@/shared/api/client'
import type { AttributeDef, Brand } from './adminApi'
import type { Category } from './marketingApi'

export type CategoryInput = Omit<Category, 'id'>
export type AttributeType = 'Text' | 'Number' | 'Choice' | 'Bool'
export type AttributeInput = Omit<AttributeDef, 'id' | 'categoryId'>
export interface ImportResult {
  applied: boolean; rows: number; productsCreated: number; variantsCreated: number; variantsUpdated: number; unchanged: number
  errors: { row: number; column: string | null; message: string }[]
}

export const catalogAdminApi = {
  categories: () => api<Category[]>('/store/categories'),
  saveCategory: (id: string | null, b: CategoryInput) =>
    api<Category>(id ? `/admin/categories/${id}` : '/admin/categories', { method: id ? 'PUT' : 'POST', body: b }),
  deleteCategory: (id: string) => api(`/admin/categories/${id}`, { method: 'DELETE' }),

  brands: () => api<Brand[]>('/store/brands'),
  saveBrand: (id: string | null, name: string) =>
    api<Brand>(id ? `/admin/brands/${id}` : '/admin/brands', { method: id ? 'PUT' : 'POST', body: { name } }),
  deleteBrand: (id: string) => api(`/admin/brands/${id}`, { method: 'DELETE' }),

  attributes: (categoryId: string) => api<AttributeDef[]>(`/admin/categories/${categoryId}/attributes`),
  saveAttribute: (categoryId: string, id: string | null, b: AttributeInput) =>
    api<AttributeDef>(`/admin/categories/${categoryId}/attributes${id ? `/${id}` : ''}`, { method: id ? 'PUT' : 'POST', body: b }),
  deleteAttribute: (id: string) => api(`/admin/attributes/${id}`, { method: 'DELETE' }),

  importProducts: (file: File, apply: boolean) => apiUpload<ImportResult>(`/admin/products/import?apply=${apply}`, file),
  exportProducts: (format: 'xlsx' | 'csv') => download(`/admin/products/export?format=${format}`, `products.${format}`),
}
