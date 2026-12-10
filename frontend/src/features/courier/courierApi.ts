import { api } from '@/shared/api/client'

export type Transport = 'OnFoot' | 'Bicycle' | 'Car'
export type CourierState = 'OffShift' | 'Free' | 'Busy' | 'Break'

export interface Shift {
  shiftId: string | null
  status: CourierState
  transport: Transport | null
  startedAt: string | null
  endedAt: string | null
  cashCollected: number
  cardCollected: number
  cashToHandOver: number
}

export interface CourierOrderItem {
  variantId: string; sku: string; name: string; quantity: number; deliveredQuantity: number | null; serials: string[] | null
}

export interface CourierOrder {
  id: string; number: number; status: string
  contactName: string; contactPhone: string | null; addressText: string | null; comment: string | null
  lat: number | null; lng: number | null
  paymentMethod: 'Online' | 'CardOnDelivery' | 'CashOnDelivery'; paymentStatus: string
  total: number; amountToCollect: number; collectedMethod: string | null; collectedAmount: number | null
  slotDate: string | null; slotFrom: string | null; slotTo: string | null; dueAt: string | null
  acceptedAt: string | null; pickedUpAt: string | null; arrivedAt: string | null; deliveredAt: string | null
  distanceMeters: number | null; codeAttemptsLeft: number | null; itemsCount: number
  items: CourierOrderItem[]
}

export interface CourierStats {
  from: string; to: string; delivered: number; failed: number; earnings: number
  cashCollected: number; cardCollected: number; cashHandedOver: number; cashToHandOver: number
  shifts: number; minutesOnShift: number; rating: number | null
}

export type Tab = 'new' | 'active' | 'done'
export type StatusAction = 'picked_up' | 'on_the_way' | 'arrived' | 'delivered' | 'failed'

const post = (body?: unknown) => ({ method: 'POST', body: body ?? {} })

export const courierApi = {
  shift: () => api<Shift>('/courier/shift'),
  start: (transport: Transport) => api<Shift>('/courier/shift/start', post({ transport })),
  end: () => api<Shift>('/courier/shift/end', post()),
  setBreak: (onBreak: boolean) => api<Shift>('/courier/shift/break', post({ onBreak })),
  location: (lat: number, lng: number) => api('/courier/location', post({ lat, lng })),
  orders: (tab: Tab) => api<CourierOrder[]>(`/courier/orders?tab=${tab}`),
  order: (id: string) => api<CourierOrder>(`/courier/orders/${id}`),
  accept: (id: string) => api<CourierOrder>(`/courier/orders/${id}/accept`, post()),
  status: (id: string, status: StatusAction, extra: { code?: string; reason?: string; comment?: string } = {}) =>
    api<CourierOrder>(`/courier/orders/${id}/status`, post({ status, ...extra })),
  pay: (id: string, method: 'cash' | 'card') => api<CourierOrder>(`/courier/orders/${id}/payment`, post({ method })),
  stats: (from: string, to: string) => api<CourierStats>(`/courier/stats?from=${from}&to=${to}`),
}

export const transportLabel: Record<Transport, string> = { OnFoot: 'Пешком', Bicycle: 'Велосипед', Car: 'Авто' }
export const stateLabel: Record<CourierState, string> = { OffShift: 'Не на смене', Free: 'Свободен', Busy: 'На заказе', Break: 'Перерыв' }

/** Что видит курьер вместо технического статуса заказа. */
export function stageLabel(o: CourierOrder): string {
  switch (o.status) {
    case 'AssignedToCourier': return o.acceptedAt ? 'Принят' : 'Новый'
    case 'PickedUp': return 'Забран со склада'
    case 'OnTheWay': return o.arrivedAt ? 'Я на месте' : 'В пути'
    case 'Delivered': return 'Доставлен'
    case 'PartiallyDelivered': return 'Доставлен частично'
    case 'NotDelivered': return 'Не доставлен'
    case 'Cancelled': return 'Отменён'
    default: return o.status
  }
}

export const isFinished = (o: CourierOrder) => ['Delivered', 'PartiallyDelivered', 'NotDelivered', 'Cancelled', 'Returned'].includes(o.status)

export const hhmm = (t: string | null) => (t ? t.slice(0, 5) : '')
export const distanceLabel = (m: number | null) => (m == null ? '' : m < 1000 ? `${Math.round(m)} м` : `${(m / 1000).toFixed(1).replace('.', ',')} км`)

/** Срок до конца окна доставки: ok / warn (меньше 30 минут) / bad (просрочен). */
export function dueState(dueAt: string | null, now = Date.now()): { tone: 'ok' | 'warn' | 'bad'; text: string } | null {
  if (!dueAt) return null
  const left = Math.round((new Date(dueAt).getTime() - now) / 60000)
  if (left < 0) return { tone: 'bad', text: `просрочен на ${durationLabel(-left)}` }
  return { tone: left <= 30 ? 'warn' : 'ok', text: `осталось ${durationLabel(left)}` }
}
export function durationLabel(min: number): string {
  if (min < 60) return `${min} мин`
  const h = Math.floor(min / 60), m = min % 60
  return m ? `${h} ч ${m} мин` : `${h} ч`
}

/** Дата YYYY-MM-DD по времени Душанбе (UTC+5). */
export function dushanbeDate(offsetDays = 0, now = new Date()): string {
  const d = new Date(now.getTime() + 5 * 3600_000 + offsetDays * 86400_000)
  return d.toISOString().slice(0, 10)
}

export const mapsLink = (o: CourierOrder) =>
  o.lat != null && o.lng != null
    ? `https://yandex.com/maps/?rtext=~${o.lat},${o.lng}&rtt=auto`
    : o.addressText ? `https://yandex.com/maps/?text=${encodeURIComponent('Душанбе ' + o.addressText)}` : null
