import { api } from '@/shared/api/client'
import type { ProductListItem } from '@/features/catalog/catalogApi'

export interface Variant {
  id: string; sku: string; name: string; price: number; oldPrice: number | null
  available: number; inStock: boolean; options?: Record<string, string> | null
}
export interface ProductAttribute { code: string; name: string; value: string; unit: string | null }
export interface OptionGroup { name: string; values: string[] }
export interface Product {
  id: string; categoryId: string; name: string; slug: string; description: string | null
  images: string[]; variants: Variant[]
  brandId?: string | null; brandName?: string | null; warrantyMonths?: number
  packageContents?: string[] | null; attributes?: ProductAttribute[] | null; optionGroups?: OptionGroup[] | null
}
export interface Compatibility { accessories: ProductListItem[]; models: ProductListItem[] }

export const productApi = {
  get: (slug: string) => api<Product>(`/store/products/${encodeURIComponent(slug)}`),
  compatibility: (slug: string) => api<Compatibility>(`/store/products/${encodeURIComponent(slug)}/compatibility`),
  notify: (variantId: string, email: string) => api(`/store/variants/${variantId}/notify`, { method: 'POST', body: { email }}),
  addToCart: (variantId: string, quantity: number) => api('/store/cart/items', { method: 'POST', body: { variantId, quantity }}),
}
