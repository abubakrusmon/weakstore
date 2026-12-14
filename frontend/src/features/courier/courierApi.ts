import { store } from '@/shared/config/store'
import { apiUpload } from '@/shared/api/client'
import { fill, translate, type Translate } from '@/shared/i18n/I18n'
import { request, timeout, tracked } from './net'
import { cached, remember } from './cache'
import { pendingOn } from './offline'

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
  variantId: string; sku: string; name: string; quantity: number; deliveredQuantity: number; serials: string[] | null
  /** Цена за штуку с учётом скидок на позицию и сумма строки. */
  unitPrice?: number; lineTotal?: number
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
  photoCount: number
  /** Сколько цифр в коде получения этого заказа (у старых заказов — 4). */
  codeLength?: number
  discount?: number; deliveryPrice?: number
  /** Нужно ли фото для обычного вручения; для остальных действий — photoRequiredFor. */
  photoRequired?: boolean; photoRequiredFor?: PhotoAction[]
}

export type PhotoAction = 'delivered' | 'partial' | 'failed' | 'left_without_handover'
export interface PartialPreview { total: number; refundAmount: number; amountToCollect: number }

/** Можно ли выполнить действие без фото вручения. Сервер проверяет это сам, здесь — чтобы курьер знал заранее. */
export const photoMissing = (o: CourierOrder, ...actions: PhotoAction[]) =>
  !o.photoCount && actions.some((a) => (a === 'delivered' && o.photoRequired) || o.photoRequiredFor?.includes(a))

export interface RouteStop {
  position: number; orderId: string; number: number; status: string; addressText: string | null
  lat: number | null; lng: number | null
  slotDate: string | null; slotFrom: string | null; slotTo: string | null; dueAt: string | null
  distanceFromPreviousMeters: number | null; etaAt: string; isLate: boolean
}
export interface Route { isManual: boolean; stops: RouteStop[]; distanceSource?: 'road' | 'straight' }
export interface CallNumber { number: string; extension?: string | null; expiresAt: string }
export interface ChatMessage { id: string; fromStaff: boolean; senderName: string | null; text: string; createdAt: string; readAt: string | null }
export interface ScheduleEntry { id: string; date: string; from: string; to: string; zoneName: string | null; note: string | null }
export interface FeedItem { id: string; kind: string; title: string; text: string; orderId: string | null; createdAt: string; isRead: boolean }
export interface Feed { unread: number; items: FeedItem[] }
export type DeliveredItem = { variantId: string; deliveredQuantity: number }

export interface CourierStats {
  from: string; to: string; delivered: number; failed: number; earnings: number
  cashCollected: number; cardCollected: number; cashHandedOver: number; cashToHandOver: number
  shifts: number; minutesOnShift: number; rating: number | null
}

export type Tab = 'new' | 'active' | 'done'
export type StatusAction = 'picked_up' | 'on_the_way' | 'arrived' | 'delivered' | 'partial' | 'failed'

const post = (body?: unknown) => ({ method: 'POST', body: body ?? {} })

export interface StatusExtra {
  code?: string; reason?: string; comment?: string
  deliveredItems?: DeliveredItem[]
  /** IMEI/серийные номера при получении на складе. */
  serials?: string[]
  /** Оставил без передачи в руки (для delivered и partial). */
  leftWithoutHandover?: boolean
}

export const PHOTO_TYPES = ['image/jpeg', 'image/png', 'image/webp']
export const PHOTO_MAX_BYTES = 5 * 1024 * 1024
export const PHOTO_MAX_PER_ORDER = 5

/** Проверка до отправки: тип и размер. Возвращает текст ошибки или null. */
export function photoProblem(file: File): string | null {
  if (!PHOTO_TYPES.includes(file.type)) return translate('Нужна картинка в формате JPEG, PNG или WebP.')
  if (file.size > PHOTO_MAX_BYTES) return translate('Файл слишком большой (максимум 5 МБ).')
  return null
}

export const courierApi = {
  shift: () => request<Shift>('/courier/shift'),
  start: (transport: Transport) => request<Shift>('/courier/shift/start', post({ transport })),
  end: () => request<Shift>('/courier/shift/end', post()),
  setBreak: (onBreak: boolean) => request<Shift>('/courier/shift/break', post({ onBreak })),
  location: (lat: number, lng: number, accuracy?: number) => request('/courier/location', post({ lat, lng, accuracy })),
  orders: (tab: Tab) => cached(`list:${tab}`, async () => {
    const list = await request<CourierOrder[]>(`/courier/orders?tab=${tab}`)
    remember(list)
    return list
  }),
  order: async (id: string) => pendingOn(id, await cached(`order:${id}`, () => request<CourierOrder>(`/courier/orders/${id}`))),
  accept: (id: string) => request<CourierOrder>(`/courier/orders/${id}/accept`, post()),
  status: (id: string, status: StatusAction, extra: StatusExtra = {}) =>
    request<CourierOrder>(`/courier/orders/${id}/status`, post({ status, ...extra })),
  pay: (id: string, method: 'cash' | 'card') => request<CourierOrder>(`/courier/orders/${id}/payment`, post({ method })),
  stats: (from: string, to: string) => request<CourierStats>(`/courier/stats?from=${from}&to=${to}`),
  route: () => request<Route>('/courier/route'),
  setRouteOrder: (orderIds: string[]) => request<Route>('/courier/route/order', { method: 'PUT', body: { orderIds } }),
  partialPreview: (id: string, deliveredItems: DeliveredItem[]) =>
    request<PartialPreview>(`/courier/orders/${id}/partial-preview`, post({ deliveredItems })),
  callNumber: (id: string) => request<CallNumber>(`/courier/orders/${id}/call-number`),
  photo: (id: string, file: File) => tracked(apiUpload<void>(`/courier/orders/${id}/photo`, file, file.name, timeout(60_000))),
  chat: () => request<ChatMessage[]>('/courier/chat?limit=100'),
  sendChat: (text: string) => request<ChatMessage>('/courier/chat', post({ text })),
  schedule: (from: string, to: string) => request<ScheduleEntry[]>(`/courier/schedule?from=${from}&to=${to}`),
  notifications: () => request<Feed>('/courier/notifications?limit=50'),
  readNotifications: (ids?: string[]) => request('/courier/notifications/read', post({ ids })),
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
export const distanceLabel = (m: number | null, t: Translate = fill) =>
  (m == null ? '' : m < 1000 ? t('{n} м', { n: Math.round(m) }) : t('{n} км', { n: (m / 1000).toFixed(1).replace('.', ',') }))

/** Срок до конца окна доставки: ok / warn (меньше 30 минут) / bad (просрочен). */
export function dueState(dueAt: string | null, now = Date.now(), t: Translate = fill): { tone: 'ok' | 'warn' | 'bad'; text: string } | null {
  if (!dueAt) return null
  const left = Math.round((new Date(dueAt).getTime() - now) / 60000)
  if (left < 0) return { tone: 'bad', text: t('просрочен на {time}', { time: durationLabel(-left, t) }) }
  return { tone: left <= 30 ? 'warn' : 'ok', text: t('осталось {time}', { time: durationLabel(left, t) }) }
}
export function durationLabel(min: number, t: Translate = fill): string {
  if (min < 60) return t('{m} мин', { m: min })
  const h = Math.floor(min / 60), m = min % 60
  return m ? t('{h} ч {m} мин', { h, m }) : t('{h} ч', { h })
}

/** Момент, сдвинутый в местное время магазина: дальше читаем его как UTC, независимо от настроек телефона. */
const local = (ms: number) => new Date(ms + store.utcOffsetHours * 3600_000).toISOString()

/** Дата YYYY-MM-DD по местному времени магазина. */
export function dushanbeDate(offsetDays = 0, now = new Date()): string {
  return local(now.getTime() + offsetDays * 86400_000).slice(0, 10)
}

type Point = { lat: number | null; lng: number | null; addressText: string | null }

export const mapsLink = (o: Point) =>
  o.lat != null && o.lng != null
    ? `https://yandex.com/maps/?rtext=~${o.lat},${o.lng}&rtt=auto`
    : o.addressText ? `https://yandex.com/maps/?text=${encodeURIComponent(`${store.city} ${o.addressText}`)}` : null

/** Весь маршрут по точкам с координатами, от текущего места курьера. */
export function routeLink(stops: Point[]): string | null {
  const points = stops.filter((s) => s.lat != null && s.lng != null).map((s) => `${s.lat},${s.lng}`)
  return points.length ? `https://yandex.com/maps/?rtext=~${points.join('~')}&rtt=auto` : stops.length ? mapsLink(stops[0]) : null
}

/** Время ЧЧ:ММ по местному времени магазина. */
export const dushanbeTime = (iso: string) => local(Date.parse(iso)).slice(11, 16)
