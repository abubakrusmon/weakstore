import { api } from '@/shared/api/client'
import type { Paged } from '@/features/cart/cartApi'

export interface Banner { id: string; title: string; imageUrl: string; linkUrl: string | null; sortOrder: number; isActive: boolean; startsAt: string | null; endsAt: string | null }
export type BannerInput = Omit<Banner, 'id'>
export interface Collection { id: string; title: string; slug: string; description: string | null; sortOrder: number; isActive: boolean; productIds: string[] }
export type CollectionInput = Omit<Collection, 'id'>
export interface Discount { id: string; name: string; percent: number; startsAt: string | null; endsAt: string | null; isActive: boolean; isRunning: boolean; categoryIds: string[]; productIds: string[] }
export type DiscountInput = Omit<Discount, 'id' | 'isRunning'>
export interface PageItem { id: string; slug: string; title: string; isPublished: boolean; updatedAt: string }
export interface PageInput { slug: string; title: string; body: string; isPublished: boolean }
export type PageFull = PageItem & { body: string }
export interface Template {
  key: string; channel: 'Sms' | 'Email' | 'Push'; description: string; title: string; body: string
  defaultTitle: string; defaultBody: string; isCustomized: boolean; placeholders: string[]; required: string[]; updatedAt: string | null
}
export interface Category { id: string; parentId: string | null; name: string; slug: string; sortOrder: number }
export interface ProductRef { id: string; name: string }

/** id = null — создание (POST), иначе правка (PUT). */
const save = <T>(base: string, id: string | null, body: unknown) =>
  api<T>(id ? `${base}/${id}` : base, { method: id ? 'PUT' : 'POST', body })
const remove = (path: string) => api(path, { method: 'DELETE' })

export const marketingApi = {
  banners: () => api<Banner[]>('/admin/banners'),
  saveBanner: (id: string | null, b: BannerInput) => save<Banner>('/admin/banners', id, b),
  deleteBanner: (id: string) => remove(`/admin/banners/${id}`),

  collections: () => api<Collection[]>('/admin/collections'),
  saveCollection: (id: string | null, b: CollectionInput) => save<Collection>('/admin/collections', id, b),
  deleteCollection: (id: string) => remove(`/admin/collections/${id}`),

  discounts: () => api<Discount[]>('/admin/discounts'),
  saveDiscount: (id: string | null, b: DiscountInput) => save<Discount>('/admin/discounts', id, b),
  deleteDiscount: (id: string) => remove(`/admin/discounts/${id}`),

  pages: () => api<PageItem[]>('/admin/pages'),
  page: (id: string) => api<PageFull>(`/admin/pages/${id}`),
  savePage: (id: string | null, b: PageInput) => save<PageFull>('/admin/pages', id, b),
  deletePage: (id: string) => remove(`/admin/pages/${id}`),

  templates: () => api<Template[]>('/admin/notification-templates'),
  saveTemplate: (key: string, channel: string, b: { title: string; body: string }) =>
    api<Template>(`/admin/notification-templates/${key}/${channel}`, { method: 'PUT', body: b }),
  resetTemplate: (key: string, channel: string) => remove(`/admin/notification-templates/${key}/${channel}`),

  categories: () => api<Category[]>('/store/categories'),
  /** Админ без права на товары ищет по витрине. */
  findProducts: (search: string, adminList: boolean) =>
    api<Paged<ProductRef>>(`${adminList ? '/admin' : '/store'}/products?search=${encodeURIComponent(search)}&page=1&pageSize=20`),
  product: (id: string) => api<ProductRef>(`/admin/products/${id}`),
}
