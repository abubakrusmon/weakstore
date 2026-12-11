import { translate } from '@/shared/i18n/I18n'
import type { Variant } from './productApi'

export type Selection = Record<string, string>

const optionsOf = (v: Variant): Selection => v.options ?? {}

/** Вариант, чьи опции в точности совпадают с выбором. */
export function matchVariant(variants: Variant[], sel: Selection): Variant | undefined {
  const keys = Object.keys(sel)
  return variants.find((v) => {
    const o = optionsOf(v)
    return keys.length === Object.keys(o).length && keys.every((k) => o[k] === sel[k])
  })
}

/** Вариант по умолчанию: первый в наличии, иначе первый. */
export function defaultVariant(variants: Variant[]): Variant | undefined {
  return variants.find((v) => v.inStock) ?? variants[0]
}

/**
 * Пользователь выбрал значение в одной группе. Если такой комбинации нет —
 * берём ближайший вариант с этим значением: сначала с максимумом совпавших опций, в наличии.
 */
export function selectOption(variants: Variant[], current: Selection, group: string, value: string): Selection {
  const next = { ...current, [group]: value }
  if (matchVariant(variants, next)) return next
  const candidates = variants.filter((v) => optionsOf(v)[group] === value)
  if (candidates.length === 0) return current
  const score = (v: Variant) =>
    Object.entries(current).filter(([k, val]) => k !== group && optionsOf(v)[k] === val).length * 10 + (v.inStock ? 1 : 0)
  const best = candidates.reduce((a, b) => (score(b) > score(a) ? b : a))
  return { ...optionsOf(best) }
}

/** Значение можно купить, если есть вариант с ним в наличии. */
export const valueInStock = (variants: Variant[], group: string, value: string) =>
  variants.some((v) => optionsOf(v)[group] === value && v.inStock)

export const optionLabel = (code: string) =>
  ({ memory: translate('Память'), color: translate('Цвет'), size: translate('Размер') } as Record<string, string>)[code] ?? code

export const warrantyText = (months: number) => {
  if (months <= 0) return null
  if (months % 12 === 0) {
    const y = months / 12
    return `${y} ${translate(y === 1 ? 'год' : y < 5 ? 'года' : 'лет')}`
  }
  return `${months} ${translate('мес.')}`
}
