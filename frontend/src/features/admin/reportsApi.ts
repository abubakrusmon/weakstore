import { api, download } from '@/shared/api/client'

export type ValueType = 'text' | 'number' | 'money' | 'percent' | 'date'
export interface Report {
  type: string; from: string; to: string; currency: string
  summary: { key: string; title: string; type: ValueType; value: unknown }[]
  tables: { key: string; title: string; columns: { key: string; title: string; type: ValueType }[]; rows: Record<string, unknown>[] }[]
}

/** Вкладки и право на каждый отчёт — как в ReportEndpoints на сервере. */
export const REPORT_TABS = [
  { type: 'sales', title: 'Продажи', perm: 'reports.sales' },
  { type: 'promo', title: 'Промо', perm: 'reports.sales' },
  { type: 'abandoned-carts', title: 'Брошенные корзины', perm: 'reports.sales' },
  { type: 'conversion', title: 'Конверсия', perm: 'reports.sales' },
  { type: 'delivery', title: 'Доставка', perm: 'reports.delivery' },
  { type: 'couriers', title: 'Курьеры', perm: 'reports.delivery' },
] as const

export const reportsApi = {
  get: (type: string, from: string, to: string) => api<Report>(`/admin/reports/${type}?from=${from}&to=${to}`),
  export: (type: string, from: string, to: string) =>
    download(`/admin/reports/${type}/export?from=${from}&to=${to}`, `report-${type}-${from}-${to}.xlsx`),
}
