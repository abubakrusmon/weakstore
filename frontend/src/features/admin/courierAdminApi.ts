import { api } from '@/shared/api/client'
import type { ChatMessage, CourierStats, ScheduleEntry } from '@/features/courier/courierApi'

export interface Tariffs { ratePerOrder: number; ratePerFailed: number }
export interface Handover { accepted: number; cashToHandOver: number }
export interface Conversation { courierId: string; courierName: string; lastText: string; lastFromStaff: boolean; lastAt: string; unread: number }
export type Shift = ScheduleEntry & { courierId: string; zoneId: string | null }
export interface ShiftInput { date: string; from: string; to: string; zoneId: string | null; note: string | null }

export const courierAdminApi = {
  tariffs: () => api<Tariffs>('/admin/couriers/tariffs'),
  setTariffs: (b: Tariffs) => api<Tariffs>('/admin/couriers/tariffs', { method: 'PUT', body: b }),
  stats: (id: string, from: string, to: string) => api<CourierStats>(`/admin/couriers/${id}/stats?from=${from}&to=${to}`),
  handover: (id: string, amount: number) => api<Handover>(`/admin/couriers/${id}/cash-handover`, { method: 'POST', body: { amount } }),
  schedule: (id: string, from: string, to: string) => api<Shift[]>(`/admin/couriers/${id}/schedule?from=${from}&to=${to}`),
  saveShift: (id: string, entryId: string | null, b: ShiftInput) =>
    api<Shift>(`/admin/couriers/${id}/schedule${entryId ? `/${entryId}` : ''}`, { method: entryId ? 'PUT' : 'POST', body: b }),
  deleteShift: (id: string, entryId: string) => api(`/admin/couriers/${id}/schedule/${entryId}`, { method: 'DELETE' }),
  conversations: () => api<Conversation[]>('/admin/couriers/chats'),
  chat: (id: string) => api<ChatMessage[]>(`/admin/couriers/${id}/chat?limit=100`),
  send: (id: string, text: string) => api<ChatMessage>(`/admin/couriers/${id}/chat`, { method: 'POST', body: { text } }),
}
