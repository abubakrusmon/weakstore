import { api } from '@/shared/api/client'
import type { ProductListItem } from '@/features/catalog/catalogApi'

export interface CardDto {
  productId: string; slug: string; name: string; image: string | null
  priceFrom: number; oldPriceFrom: number | null; inStock: boolean; variantId: string | null
}
export interface Favorite { product: CardDto; priceWhenAdded: number; priceDropped: boolean; addedAt: string }
export interface Banner { id: string; title: string; imageUrl: string; linkUrl: string | null }
export interface Collection { title: string; slug: string; description: string | null; products: CardDto[] }
export interface Compare {
  products: { id: string; name: string; slug: string; image: string | null; priceFrom: number; brandName: string | null; warrantyMonths: number }[]
  rows: { code: string; name: string; unit: string | null; values: (string | null)[]; differs: boolean }[]
}
export interface Tracking {
  status: string; isTracking: boolean; courierName: string | null; lat: number | null; lng: number | null
  locationUpdatedAt: string | null; arrivedAt: string | null; dueAt: string | null
  etaAt?: string | null; etaMinutes?: number | null; stopsBefore?: number | null
}
export interface MyReview {
  id: string; productName: string; productSlug: string; rating: number; text: string | null
  status: string; rejectReason: string | null; createdAt: string
}

export const toListItem = (c: CardDto): ProductListItem => ({
  id: c.productId, name: c.name, slug: c.slug, image: c.image, priceFrom: c.priceFrom, oldPriceFrom: c.oldPriceFrom, inStock: c.inStock,
})

export const shopperApi = {
  favorites: () => api<Favorite[]>('/store/favorites/'),
  favoriteIds: () => api<string[]>('/store/favorites/ids'),
  addFavorite: (productId: string) => api('/store/favorites/', { method: 'POST', body: { productId } }),
  removeFavorite: (productId: string) => api(`/store/favorites/${productId}`, { method: 'DELETE' }),
  banners: () => api<Banner[]>('/store/banners'),
  collections: () => api<Collection[]>('/store/collections'),
  compare: (slugs: string[]) => api<Compare>(`/store/compare?slugs=${slugs.map(encodeURIComponent).join(',')}`),
  tracking: (orderId: string) => api<Tracking>(`/store/orders/${orderId}/tracking`),
  rateDelivery: (orderId: string, score: number, comment: string | null) =>
    api(`/store/orders/${orderId}/rate-delivery`, { method: 'POST', body: { score, comment } }),
  myReviews: () => api<MyReview[]>('/store/reviews/mine'),
  deleteReview: (id: string) => api(`/store/reviews/${id}`, { method: 'DELETE' }),
  notificationSettings: () => api<{ marketingConsent: boolean }>('/store/notification-settings'),
  setNotificationSettings: (marketingConsent: boolean) =>
    api<{ marketingConsent: boolean }>('/store/notification-settings', { method: 'PUT', body: { marketingConsent } }),
  deleteAccount: (password: string) => api('/account/', { method: 'DELETE', body: { password: password || null } }),
}
