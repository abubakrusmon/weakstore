import { api, apiUpload } from '@/shared/api/client'
import type { Order, Paged } from '@/features/cart/cartApi'

export type AdminOrder = Order & { courierId: string | null }

export interface OrderVariant { variantId: string; sku: string; name: string; price: number; available: number }
export interface OrderZone { id: string; name: string; price: number; freeFrom: number | null; minOrderAmount: number }
export interface NewOrder {
  contactName: string; contactPhone: string; deliveryType: string; paymentMethod: string
  addressText: string | null; zoneId: string | null; comment: string | null; items: { variantId: string; quantity: number }[]
}
export interface OrderContact { contactName: string; contactPhone: string; addressText: string | null; comment: string | null }

export interface Courier {
  id: string; name: string; phone: string | null; email: string | null; isBlocked: boolean
  transport: 'OnFoot' | 'Bicycle' | 'Car'; status: 'OffShift' | 'Free' | 'Busy' | 'Break'; zoneIds: string[]; rating: number
}
export interface CourierInput { name: string; phone: string; email: string | null; transport: Courier['transport']; zoneIds: string[] }

export interface AdminVariant { id: string; sku: string; name: string; price: number; oldPrice: number | null; isActive: boolean; quantity: number; reserved: number; weightGrams?: number; options?: Record<string, string> | null }
export interface AdminProduct {
  id: string; name: string; slug: string; status: 'Draft' | 'Published' | 'Hidden'; images: string[]; variants: AdminVariant[]
  categoryId?: string; brandId?: string | null; description?: string | null
  warrantyMonths?: number; packageContents?: string[] | null; attributes?: Record<string, string> | null
}
export interface Brand { id: string; name: string }
export interface AttributeDef { id: string; categoryId: string; code: string; name: string; type: string; unit: string | null; isFilterable: boolean; isComparable: boolean; sortOrder: number; options: string[] }
export interface VariantDraft { id?: string; sku: string; name: string; price: number; oldPrice: number | null; weightGrams: number; initialQuantity?: number; isActive?: boolean; options: Record<string, string> }
export interface ProductSave {
  categoryId: string; brandId: string | null; name: string; slug: string; description: string | null; status: AdminProduct['status']
  warrantyMonths: number; packageContents: string[]; attributes: Record<string, string | null>
}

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
  roleTemplateIds?: string[]; overrides?: { permission: string; effect: string }[]
}
export interface RoleTemplate { id: string; name: string; description: string | null; isSystem: boolean; permissions: string[] }
export interface AuditEntry { id: string; userName: string | null; action: string; entity: string; entityId: string | null; ip: string | null; createdAt: string }
export interface Zone { id: string; name: string; price: number; freeFrom: number | null; minOrderAmount: number; expressEnabled: boolean; isActive: boolean; polygonGeoJson?: string | null; districts?: string[] }
export interface ZoneInput { name: string; price: number; freeFrom: number | null; minOrderAmount: number; polygonGeoJson: string | null; districts: string[]; expressEnabled: boolean; isActive: boolean }
export interface Slot { id: string; zoneId: string; date: string; from: string; to: string; capacity: number; booked: number }

export interface Dashboard {
  from: string; to: string; currency: string; orders: number; delivered: number; cancelled: number; notDelivered: number
  byStatus: Record<string, number> | { status: string; count: number }[]
  revenue: number | null; averageCheck: number | null; onTimeShare: number | null
  days: { date: string; orders: number; delivered: number; revenue: number | null }[]
  topProducts: { productId: string; name: string; quantity: number; revenue: number | null }[]
  problemOrders: { id: string; number: number; status: string; reason: string; createdAt: string; dueAt: string | null }[]
  couriersOnShift: unknown[] | null; lowStock: unknown[] | null; pendingReviews: number | null
}

export interface Customer { id: string; name: string; phone: string | null; email: string | null; isBlocked: boolean; createdAt: string; lastLoginAt: string | null; ordersCount: number; totalSpent: number }
export interface CustomerDetails {
  customer: Customer; masked: boolean
  addresses: { id: string; text: string; isDefault: boolean }[]
  orders: { id: string; number: number; status: string; total: number; createdAt: string }[]
}
export interface AdminReview {
  id: string; productId: string; productName: string; userId: string; userName: string; rating: number; text: string | null
  status: string; rejectReason: string | null; createdAt: string; photoUrls: string[]
}

export interface DispatchOrder { id: string; number: number; status: string; addressText: string | null; lat: number | null; lng: number | null; dueAt: string | null; acceptedAt: string | null; zoneId: string | null; total: number }
export interface LiveCourier {
  id: string; name: string; phone: string | null; transport: Courier['transport']; status: Courier['status']
  lat: number | null; lng: number | null; locationUpdatedAt: string | null; orders: DispatchOrder[]; locationAccuracy: number | null; locationSuspicious: boolean
}
export interface LiveDispatch { couriers: LiveCourier[]; unassigned: DispatchOrder[] }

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
  createOrder: (b: NewOrder) => api<AdminOrder>('/admin/orders', post(b)),
  orderProducts: (search: string) => api<OrderVariant[]>(`/admin/order-products${q({ search })}`),
  orderZones: () => api<OrderZone[]>('/admin/order-zones'),
  editContact: (id: string, b: OrderContact) => api<AdminOrder>(`/admin/orders/${id}/contact`, { ...post(b), method: 'PUT' }),
  changeStatus: (id: string, status: string, comment: string | null) => api<AdminOrder>(`/admin/orders/${id}/status`, post({ status, comment, force: false })),
  assign: (id: string, courierId: string) => api<AdminOrder>(`/admin/orders/${id}/assign`, post({ courierId })),
  refund: (id: string, amount: number | null, reason: string) => api<AdminOrder>(`/admin/orders/${id}/refund`, post({ amount, reason })),

  couriers: () => api<Courier[]>('/admin/couriers'),
  createCourier: (b: CourierInput) => api<{ courier: Courier; temporaryPassword: string }>('/admin/couriers', post(b)),
  blockCourier: (id: string, block: boolean) => api(`/admin/couriers/${id}/block`, post({ block })),
  resetCourierPassword: (id: string) => api<{ temporaryPassword: string }>(`/admin/couriers/${id}/reset-password`, post()),
  zones: () => api<Zone[]>('/admin/zones'),
  createZone: (b: Pick<ZoneInput, 'name' | 'price' | 'freeFrom' | 'minOrderAmount' | 'polygonGeoJson'>) => api<Zone>('/admin/zones', post(b)),
  updateZone: (id: string, b: ZoneInput) => api<Zone>(`/admin/zones/${id}`, { method: 'PUT', body: b }),
  deleteZone: (id: string) => api(`/admin/zones/${id}`, { method: 'DELETE' }),
  slots: (f: { zoneId?: string; from?: string; to?: string }) => api<Slot[]>(`/admin/slots${q(f)}`),
  createSlot: (b: { zoneId: string; date: string; from: string; to: string; capacity: number }) => api<Slot>('/admin/slots', post(b)),
  updateSlot: (id: string, b: { from: string; to: string; capacity: number }) => api<Slot>(`/admin/slots/${id}`, { method: 'PUT', body: b }),
  deleteSlot: (id: string) => api(`/admin/slots/${id}`, { method: 'DELETE' }),

  dashboard: (from: string, to: string) => api<Dashboard>(`/admin/dashboard${q({ from, to })}`),
  customers: (f: { search?: string; blocked?: boolean; page?: number }) => api<Paged<Customer>>(`/admin/customers${q({ page: 1, pageSize: 30, ...f })}`),
  customer: (id: string) => api<CustomerDetails>(`/admin/customers/${id}`),
  blockCustomer: (id: string, block: boolean) => api(`/admin/customers/${id}/block`, post({ block })),
  reviews: (f: { status?: string; page?: number }) => api<Paged<AdminReview>>(`/admin/reviews${q({ page: 1, pageSize: 30, ...f })}`),
  moderateReview: (id: string, approve: boolean, reason: string | null) => api(`/admin/reviews/${id}/moderate`, post({ approve, reason })),
  live: () => api<LiveDispatch>('/admin/couriers/live'),
  reassign: (orderId: string, courierId: string, reason: string | null) => api(`/admin/orders/${orderId}/reassign`, post({ courierId, reason })),
  assignOrder: (orderId: string, courierId: string) => api(`/admin/orders/${orderId}/assign`, post({ courierId })),

  products: (f: { search?: string; status?: string; page?: number }) => api<Paged<AdminProduct>>(`/admin/products${q({ page: 1, pageSize: 20, ...f })}`),
  changePrice: (variantId: string, price: number, oldPrice: number | null) => api<AdminVariant>(`/admin/variants/${variantId}/price`, { method: 'PUT', body: { price, oldPrice } }),
  product: (id: string) => api<AdminProduct>(`/admin/products/${id}`),
  brands: () => api<Brand[]>('/store/brands'),
  attributeDefs: (categoryId: string) => api<AttributeDef[]>(`/admin/categories/${categoryId}/attributes`),
  createProduct: (b: ProductSave, variants: VariantDraft[]) =>
    api<AdminProduct>('/admin/products', post({
      ...b, images: null, publish: b.status === 'Published',
      variants: variants.map((v) => ({ sku: v.sku, name: v.name, price: v.price, oldPrice: v.oldPrice, weightGrams: v.weightGrams, initialQuantity: v.initialQuantity ?? 0, options: v.options })),
    })),
  updateProduct: (id: string, b: ProductSave, variants: VariantDraft[]) =>
    api<AdminProduct>(`/admin/products/${id}`, { method: 'PUT', body: {
      ...b, images: null,
      variants: variants.map((v) => ({ id: v.id ?? null, sku: v.sku, name: v.name, price: v.price, oldPrice: v.oldPrice, weightGrams: v.weightGrams, isActive: v.isActive ?? true, options: v.options })),
    } }),
  uploadImage: (id: string, file: File) => apiUpload<AdminProduct>(`/admin/products/${id}/images`, file),
  deleteImage: (id: string, url: string) => api<AdminProduct>(`/admin/products/${id}/images${q({ url })}`, { method: 'DELETE' }),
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
  createAdmin: (b: { name: string; email: string | null; phone: string | null; isSuperAdmin: boolean; confirmPassword: string; roleTemplateIds?: string[] }) =>
    api<{ admin: AdminUser; temporaryPassword: string }>('/superadmin/admins', post(b)),
  roleTemplates: () => api<RoleTemplate[]>('/superadmin/role-templates'),
  setAdminPermissions: (id: string, roleTemplateIds: string[], overrides: { permission: string; effect: string }[]) =>
    api<AdminUser>(`/superadmin/admins/${id}/permissions`, { method: 'PUT', body: { roleTemplateIds, overrides } }),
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
