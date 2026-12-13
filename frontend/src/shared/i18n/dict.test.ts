import { describe, expect, it } from 'vitest'
import { en, tg } from './dict'
import { enPanels, tgPanels } from './dict.panels'
import { enUi, tgUi } from './dict.ui'
import { enMore, tgMore } from './dict.more'
import { courierStatusLabel, ORDER_STATUSES, productStatusLabel, promoTypeLabel, transportLabel } from '@/features/admin/adminApi'
import { methodLabel, payStatusLabel, statusLabel } from '@/features/cart/cartApi'

const sources = import.meta.glob(['/src/features/**/*.{ts,tsx}', '/src/shared/ui/*.tsx', '!/src/**/*.test.*'], { query: '?raw', import: 'default', eager: true }) as Record<string, string>

const keys = [...new Set(Object.values(sources).flatMap((code) => [...code.matchAll(/\bt\(\s*'((?:[^'\\\n]|\\.)*)'/g)].map((m) => m[1])))]
// Подписи статусов лежат в таблицах и в t() попадают переменной.
const labels = [
  ...ORDER_STATUSES.map(statusLabel), ...['Created', 'Returned'].map(statusLabel).filter((x) => /[а-яё]/i.test(x)),
  ...['Pending', 'Authorized', 'Paid', 'Voided', 'Refunded', 'PartiallyRefunded', 'Failed'].map(payStatusLabel),
  ...(['Online', 'CardOnDelivery', 'CashOnDelivery'] as const).map(methodLabel),
  ...(['OffShift', 'Free', 'Busy', 'Break'] as const).map(courierStatusLabel),
  ...(['OnFoot', 'Bicycle', 'Car'] as const).map(transportLabel),
  ...['Draft', 'Published', 'Hidden'].map(productStatusLabel),
  ...(['FixedAmount', 'FreeDelivery'] as const).map(promoTypeLabel),
  'Не доставлен', 'Просрочен', 'Не принят курьером', 'Не оплачен', 'На модерации', 'Опубликован', 'Отклонён', 'Скрыт',
]

const holes = (s: string) => (s.match(/\{\w+\}/g) ?? []).sort().join()

describe('переводы', () => {
  it('у каждого текста в t() есть английский и таджикский вариант', () => {
    expect(keys.length).toBeGreaterThan(300)
    const all = { en: { ...en, ...enPanels, ...enUi, ...enMore }, tg: { ...tg, ...tgPanels, ...tgUi, ...tgMore } }
    expect(keys.filter((k) => !(k in all.en))).toEqual([])
    expect(keys.filter((k) => !(k in all.tg))).toEqual([])
    expect(labels.filter((k) => !(k in all.en) || !(k in all.tg))).toEqual([])
  })

  it('подстановки в переводах те же, что в оригинале', () => {
    const broken = [...Object.entries(enPanels), ...Object.entries(tgPanels), ...Object.entries(enUi), ...Object.entries(tgUi)].filter(([ru, other]) => holes(ru) !== holes(other))
    expect(broken).toEqual([])
  })
})
