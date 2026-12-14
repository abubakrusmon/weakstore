import { translate } from '@/shared/i18n/I18n'
import { api } from '@/shared/api/client'

export interface CartItem {
  variantId: string; productId: string; productName: string; variantName: string; sku: string; image: string | null
  price: number; oldPrice: number | null; quantity: number; isSelected: boolean; available: number
  lineTotal: number; warning: string | null; promotionName?: string | null; slug?: string | null
}

export interface Cart {
  cartId: string; guestToken: string | null; items: CartItem[]
  subtotal: number; promoCode: string | null; discount: number; promoError: string | null; total: number
  freeDelivery?: boolean; bonusBalance?: number; bonusApplied?: number; bonusMax?: number; bonusWillEarn?: number
}

export type DeliveryType = 'Courier' | 'Pickup'
export type PaymentMethod = 'Online' | 'CardOnDelivery' | 'CashOnDelivery'

export interface Slot { id: string; zoneId: string; date: string; from: string; to: string; freePlaces: number }
export interface SavedAddress {
  id: string; text: string; lat: number | null; lng: number | null; isDefault: boolean
  apartment?: string | null; entrance?: string | null; floor?: string | null; intercom?: string | null; comment?: string | null
}
export interface AddressInput {
  text: string; lat: number | null; lng: number | null; entrance: string | null; floor: string | null
  apartment: string | null; intercom: string | null; comment: string | null; isDefault: boolean
}

export interface CheckoutInput {
  deliveryType: DeliveryType; paymentMethod: PaymentMethod; contactName: string; contactPhone: string
  addressText: string | null; lat: number | null; lng: number | null; comment: string | null; slotId: string | null; zoneId: string | null
  addressId?: string | null; phoneCode?: string | null
}

export interface OrderItem { variantId: string; sku: string; name: string; unitPrice: number; quantity: number; deliveredQuantity?: number; lineTotal: number; id?: string }
export interface OrderHistory { status: string; comment: string | null; createdAt: string }
export interface Order {
  id: string; number: number; status: string; deliveryType: DeliveryType; paymentMethod: PaymentMethod; paymentStatus: string
  contactName: string; contactPhone: string; addressText: string | null; comment?: string | null
  subtotal: number; discount: number; deliveryPrice: number; total: number; items: OrderItem[]
  createdAt?: string; deliveryCode?: string | null; history?: OrderHistory[]
}
export interface CheckoutResult { order: Order; paymentUrl: string | null; paymentError?: string | null }
export interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }

export interface ReceiptLine { sku: string; name: string; unitPrice: number; quantity: number; deliveredQuantity: number; lineTotal: number }
export interface Receipt {
  number: string; orderNumber: number; generatedAt: string; currency: string; contactName: string; lines: ReceiptLine[]
  subtotal: number; promoDiscount: number; bonusDiscount: number; deliveryPrice: number; total: number
  paymentMethod: PaymentMethod; paymentStatus: string; paidAmount: number; refundedAmount: number
}
export interface DeliveryCheck { zoneId: string; zoneName: string; price: number; freeFrom: number | null; minOrderAmount: number | null; currency: string }
export interface BonusTx { id: string; type: string; amount: number; comment: string | null; createdAt: string; expiresAt: string | null }
export interface BonusAccount {
  balance: number; isEnabled: boolean; accrualPercent: number; maxSpendPercent: number; lifetimeDays: number
  expiringSoon: number; expiringAt: string | null; transactions: BonusTx[]
}

const c = '/store/cart'
const opt = { optional: true } as const
const json = (method: string, body?: unknown) => ({ method, body })

export const cartApi = {
  get: () => api<Cart>(`${c}/`, opt),
  add: (variantId: string, quantity: number) => api<Cart>(`${c}/items`, { ...opt, method: 'POST', body: { variantId, quantity } }),
  setQuantity: (variantId: string, quantity: number) => api<Cart>(`${c}/items/${variantId}`, { ...opt, method: 'PATCH', body: { quantity } }),
  remove: (variantId: string) => api<Cart>(`${c}/items/${variantId}`, { ...opt, method: 'DELETE' }),
  select: (variantId: string, selected: boolean) => api<Cart>(`${c}/items/${variantId}/selected`, { ...opt, method: 'PUT', body: { selected } }),
  applyPromo: (code: string) => api<Cart>(`${c}/promo`, { ...opt, method: 'PUT', body: { code } }),
  removePromo: () => api<Cart>(`${c}/promo`, { ...opt, method: 'DELETE' }),
  setBonus: (amount: number) => api<Cart>(`${c}/bonus`, { ...opt, method: 'PUT', body: { amount } }),
  toFavorites: (variantId: string) => api<Cart>(`${c}/items/${variantId}/to-favorites`, { ...opt, method: 'POST' }),

  // Весь магазин теперь только для вошедших — токен нужен и для слотов.
  slots: () => api<Slot[]>('/store/delivery/slots'),
  deliveryCheck: (address: string) => api<DeliveryCheck>(`/store/delivery/check?address=${encodeURIComponent(address)}`),
  addresses: () => api<SavedAddress[]>('/account/addresses'),
  /** Idempotency-Key: один и тот же ключ для повтора того же запроса, новый — для новой попытки. */
  checkout: (b: CheckoutInput, idempotencyKey: string) =>
    api<CheckoutResult>('/store/orders', { ...json('POST', b), headers: { 'Idempotency-Key': idempotencyKey } }),
  sendPhoneCode: (phone: string) => api<{ resendAfterSeconds: number; expiresInSeconds: number }>('/store/orders/phone-code', json('POST', { phone })),
  order: (id: string) => api<Order>(`/store/orders/${id}`),
  orders: (page = 1, pageSize = 20) => api<Paged<Order>>(`/store/orders?page=${page}&pageSize=${pageSize}`),
  cancel: (id: string) => api<Order>(`/store/orders/${id}/cancel`, json('POST', {})),
  pay: (id: string) => api<{ url: string }>(`/store/orders/${id}/pay`, json('POST', {})),
  receipt: (id: string) => api<Receipt>(`/store/orders/${id}/receipt`),

  createAddress: (b: AddressInput) => api<SavedAddress>('/account/addresses', json('POST', b)),
  updateAddress: (id: string, b: AddressInput) => api<SavedAddress>(`/account/addresses/${id}`, json('PUT', b)),
  setDefaultAddress: (id: string) => api(`/account/addresses/${id}/default`, json('POST', {})),
  deleteAddress: (id: string) => api(`/account/addresses/${id}`, { method: 'DELETE' }),
  bonuses: () => api<BonusAccount>('/store/bonuses'),
}

export const slotLabel = (s: Slot) => {
  const [, m, d] = s.date.split('-')
  return `${d}.${m}, ${s.from.slice(0, 5)}–${s.to.slice(0, 5)} (${translate('мест')}: ${s.freePlaces})`
}

const statusRu: Record<string, string> = {
  Created: 'Создан', AwaitingPayment: 'Ожидает оплаты', Paid: 'Оплачен', Confirmed: 'Подтверждён', Assembling: 'Собирается',
  ReadyForDelivery: 'Готов к доставке', AssignedToCourier: 'Передан курьеру', PickedUp: 'Забран курьером', OnTheWay: 'В пути',
  Delivered: 'Доставлен', PartiallyDelivered: 'Доставлен частично', NotDelivered: 'Не доставлен', Cancelled: 'Отменён',
}
export const statusLabel = (s: string) => statusRu[s] ?? s

const payStatusRu: Record<string, string> = {
  Pending: 'Ожидает оплаты', Authorized: 'Сумма заблокирована на карте', Paid: 'Оплачен', Voided: 'Блокировка снята',
  Refunded: 'Возвращён', PartiallyRefunded: 'Возвращён частично', Failed: 'Ошибка оплаты',
}
export const payStatusLabel = (s: string) => payStatusRu[s] ?? s

export const methodLabel = (m: PaymentMethod) =>
  ({ Online: 'Онлайн картой', CardOnDelivery: 'Картой курьеру', CashOnDelivery: 'Наличными курьеру' })[m] ?? m

/** Заказ, который ещё можно отменить самому: до передачи курьеру. */
export const canCancel = (o: Order) => ['Created', 'AwaitingPayment', 'Paid', 'Confirmed', 'Assembling', 'ReadyForDelivery'].includes(o.status)
export const awaitingPayment = (o: Order) => o.paymentMethod === 'Online' && o.status === 'AwaitingPayment'
