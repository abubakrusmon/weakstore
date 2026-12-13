import { api, download } from '@/shared/api/client'
import type { Report } from './reportsApi'

export interface Serial { id: string; variantId: string; warehouseId: string; number: string; status: string; orderId: string | null; createdAt: string }
export interface AutoAssignStatus { enabled: boolean; maxOrders: number; waiting: number }
export interface Decision { id: string; orderId: string; orderNumber: number; courierName: string | null; outcome: string; summary: string; createdAt: string }
export interface Payouts {
  from: string; to: string; currency: string; totalEarnings: number
  couriers: { courierId: string; name: string; phone: string | null; delivered: number; failed: number; earnings: number; cashToHandOver: number }[]
}
export interface BonusSettingsData { isEnabled: boolean; accrualPercent: number; maxSpendPercent: number; lifetimeDays: number }
export interface Session { id: string; device: string | null; ip: string | null; createdAt: string; expiresAt: string }

const post = (body: unknown) => ({ method: 'POST', body })
type Move = { variantId: string; quantity: number; serials: string[] | null }

export const opsApi = {
  receive: (b: Move & { warehouseId: string; reason: string | null }) => api('/admin/stock/receive', post(b)),
  writeOff: (b: Move & { warehouseId: string; reason: string }) => api('/admin/stock/writeoff', post(b)),
  transfer: (b: Move & { fromWarehouseId: string; toWarehouseId: string }) => api('/admin/stock/transfer', post(b)),
  inventory: (warehouseId: string, variantId: string, actualQuantity: number) =>
    api(`/admin/warehouses/${warehouseId}/inventory`, post({ lines: [{ variantId, actualQuantity }], comment: 'Пересчёт через панель' })),
  findSerial: (number: string) => api<Serial>(`/admin/serials/${encodeURIComponent(number)}`),
  serials: (variantId: string) => api<{ items: Serial[] }>(`/admin/serials?variantId=${variantId}&pageSize=200`),
  assignSerials: (orderId: string, itemId: string, serials: string[]) => api(`/admin/orders/${orderId}/items/${itemId}/serials`, post({ serials })),
  releaseSerials: (orderId: string, serials: string[]) => api(`/admin/orders/${orderId}/serials/release`, post({ serials })),

  autoAssignStatus: () => api<AutoAssignStatus>('/admin/delivery/auto-assign'),
  autoAssignLog: () => api<{ items: Decision[] }>('/admin/delivery/auto-assign/log?page=1&pageSize=10'),
  autoAssignRun: () => api<{ assigned: number; noCourier: number; conflict: boolean }>('/admin/delivery/auto-assign/run', post({})),

  payouts: (from: string, to: string) => api<Payouts>(`/admin/couriers/payouts?from=${from}&to=${to}`),
  exportPayouts: (from: string, to: string) => download(`/admin/couriers/payouts/export?from=${from}&to=${to}`, `payouts-${from}-${to}.xlsx`),
  finance: (from: string, to: string) => api<Report>(`/superadmin/reports/finance?from=${from}&to=${to}`),
  exportFinance: (from: string, to: string) => download(`/superadmin/reports/finance/export?from=${from}&to=${to}`, `finance-${from}-${to}.xlsx`),

  bonusSettings: () => api<BonusSettingsData>('/admin/bonuses/settings'),
  saveBonusSettings: (b: BonusSettingsData) => api<BonusSettingsData>('/admin/bonuses/settings', { method: 'PUT', body: b }),

  sessions: (adminId: string) => api<Session[]>(`/superadmin/admins/${adminId}/sessions`),
  endSessions: (adminId: string) => api(`/superadmin/admins/${adminId}/sessions`, { method: 'DELETE' }),
}

/** IMEI из поля ввода: через пробел, запятую или с новой строки. */
export const parseSerials = (text: string) => text.split(/[\s,;]+/).filter(Boolean)
