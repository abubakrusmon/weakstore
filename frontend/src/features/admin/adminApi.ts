import { api } from '@/shared/api/client'
import type { Order, Paged } from '@/features/cart/cartApi'

export type AdminOrder = Order & { courierId: string | null }

export interface Courier {
  id: string; name: string; phone: string | null; email: string | null; isBlocked: boolean
  transport: 'OnFoot' | 'Bicycle' | 'Car'; status: 'OffShift' | 'Free' | 'Busy' | 'Break'; zoneIds: string[]; rating: number
}
export interface CourierInput { name: string; phone: string; email: string | null; transport: Courier['transport']; zoneIds: string[] }

export interface AdminVariant { id: string; sku: string; name: string; price: number; oldPrice: number | null; isActive: boolean; quantity: number; reserved: number }
export interface AdminProduct { id: string; name: string; slug: string; status: 'Draft' | 'Published' | 'Hidden'; images: string[]; variants: AdminVariant[] }

export interface Warehouse { id: string; name: string; address: string | null }
export interface StockRow {
  variantId: string; sku: string; productName: string; variantName: string; warehouseId: string; warehouseName: string
  quantity: number; reserved: number; available: number; lowStockThreshold: number; isLow: boolean
}

export interface Promo {
  id: string; code: string; type: 'Percent' | 'FixedAmount' | 'FreeDelivery'; value: number; minOrderAmount: number
  validFrom: string | null; validTo: string | null; usageLimit: number | null; usedCount: number; isActive: boolean
}
export interface PromoInput { code: string; type: Promo['type']; value: number; minOrderAmount: number; validFrom: string | null; validTo: string | null; usageLimit: number | null }

export interface AdminUser {
  id: string; name: string; email: string | null; phone: string | null; type: 'Admin' | 'SuperAdmin'; isBlocked: boolean
  createdAt: string; lastLoginAt: string | null
}
export interface AuditEntry { id: string; userName: string | null; action: string; entity: string; entityId: string | null; ip: string | null; createdAt: string }
export interface Zone { id: string; name: string; isActive: boolean }

const post = (body?: unknown) => ({ method: 'POST', body: body ?? {} })
const q = (o: Record<string, string | number | boolean | undefined | null>) => {
  const p = new URLSearchParams()
  for (const [k, v] of Object.entries(o)) if (v !== undefined && v !== null && v !== '' && v !== false) p.set(k, String(v))
  const s = p.toString()
  return s ? `?${s}` : ''
}

export const adminApi = {
  orders: (f: { status?: string; search?: string; page?: number; pageSize?: number }) =>
    api<Paged<AdminOrder>>(`/admin/orders${q({ page: 1, pageSize: 20, ...f })}`),
  order: (id: string) => api<AdminOrder>(`/admin/orders/${id}`),
  changeStatus: (id: string, status: string, comment: string | null) => api<AdminOrder>(`/admin/orders/${id}/status`, post({ status, comment, force: false })),
  assign: (id: string, courierId: string) => api<AdminOrder>(`/admin/orders/${id}/assign`, post({ courierId })),
  refund: (id: string, amount: number | null, reason: string) => api<AdminOrder>(`/admin/orders/${id}/refund`, post({ amount, reason })),

  couriers: () => api<Courier[]>('/admin/couriers'),
  createCourier: (b: CourierInput) => api<{ courier: Courier; temporaryPassword: string }>('/admin/couriers', post(b)),
  blockCourier: (id: string, block: boolean) => api(`/admin/couriers/${id}/block`, post({ block })),
  zones: () => api<Zone[]>('/admin/zones'),

  products: (f: { search?: string; status?: string; page?: number }) => api<Paged<AdminProduct>>(`/admin/products${q({ page: 1, pageSize: 20, ...f })}`),
  changePrice: (variantId: string, price: number, oldPrice: number | null) => api<AdminVariant>(`/admin/variants/${variantId}/price`, { method: 'PUT', body: { price, oldPrice } }),
  deleteProduct: (id: string) => api(`/admin/products/${id}`, { method: 'DELETE' }),

  warehouses: () => api<Warehouse[]>('/admin/warehouses'),
  stock: (f: { warehouseId?: string; onlyLow?: boolean; search?: string; page?: number; pageSize?: number }) =>
    api<Paged<StockRow>>(`/admin/stock${q({ page: 1, pageSize: 20, ...f })}`),
  receive: (variantId: string, warehouseId: string, quantity: number, reason: string | null) =>
    api('/admin/stock/receive', post({ variantId, warehouseId, quantity, reason })),

  promos: () => api<Promo[]>('/admin/promo-codes'),
  createPromo: (b: PromoInput) => api<Promo>('/admin/promo-codes', post(b)),
  deactivatePromo: (id: string) => api(`/admin/promo-codes/${id}/deactivate`, post()),

  admins: (search?: string) => api<AdminUser[]>(`/superadmin/admins${q({ search })}`),
  createAdmin: (b: { name: string; email: string | null; phone: string | null; isSuperAdmin: boolean; confirmPassword: string }) =>
    api<{ admin: AdminUser; temporaryPassword: string }>('/superadmin/admins', post(b)),
  blockAdmin: (id: string, block: boolean) => api(`/superadmin/admins/${id}/block`, post({ block })),
  resetAdminPassword: (id: string) => api<{ temporaryPassword: string }>(`/superadmin/admins/${id}/reset-password`, post()),
  audit: (f: { action?: string; entity?: string; page?: number }) => api<Paged<AuditEntry>>(`/superadmin/audit-log${q({ page: 1, pageSize: 30, ...f })}`),
}

export const transportLabel = (t: Courier['transport']) => ({ OnFoot: 'Пешком', Bicycle: 'Велосипед', Car: 'Авто' })[t] ?? t
export const courierStatusLabel = (s: Courier['status']) => ({ OffShift: 'Не на смене', Free: 'Свободен', Busy: 'Занят', Break: 'Перерыв' })[s] ?? s
export const productStatusLabel = (s: string) => ({ Draft: 'Черновик', Published: 'Опубликован', Hidden: 'Скрыт' })[s] ?? s
export const promoTypeLabel = (t: Promo['type']) => ({ Percent: '%', FixedAmount: 'сом.', FreeDelivery: 'Бесплатная доставка' })[t] ?? t
export const ORDER_STATUSES = ['AwaitingPayment', 'Paid', 'Confirmed', 'Assembling', 'ReadyForDelivery', 'AssignedToCourier', 'PickedUp', 'OnTheWay', 'Delivered', 'PartiallyDelivered', 'NotDelivered', 'Cancelled']

/** Цвет плашки статуса заказа. */
export const tone = (status: string) =>
  ['Delivered', 'Paid', 'Confirmed'].includes(status) ? 'ok'
    : ['Cancelled', 'NotDelivered'].includes(status) ? 'bad'
      : ['AwaitingPayment', 'PartiallyDelivered'].includes(status) ? 'warn' : 'info'
