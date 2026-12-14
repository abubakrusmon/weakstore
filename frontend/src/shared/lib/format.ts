import { translate } from '@/shared/i18n/I18n'
import { store } from '@/shared/config/store'
const num = new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 2 })
export const money = (v: number) => `${num.format(v).replace(/[  ]/g, ' ')} ${translate(store.currency)}`

export const discountPercent = (price: number, old?: number | null) =>
  old && old > price ? Math.round((1 - price / old) * 100) : 0

/** plural(5, 'товар', 'товара', 'товаров') → «5 товаров» */
export function plural(n: number, one: string, few: string, many: string): string {
  const m10 = n % 10, m100 = n % 100
  const w = m10 === 1 && m100 !== 11 ? one : m10 >= 2 && m10 <= 4 && (m100 < 10 || m100 >= 20) ? few : many
  return `${n} ${w}`
}

export const dateTime = (iso: string) =>
  new Date(iso).toLocaleString('ru-RU', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
