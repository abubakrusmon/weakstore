/**
 * Копия заказов и профиля курьера на телефоне: без связи заказы можно читать, даже после перезапуска приложения.
 * В копии есть адреса и телефоны клиентов, поэтому она стирается при выходе и окончании сессии.
 */
import { ApiError } from '@/shared/api/client'
import type { User } from '@/shared/api/types'

const ORDERS = 'wk_courier_cache'
const PROFILE = 'wk_courier_profile'

const read = <T>(key: string, empty: T): T => {
  try { return (JSON.parse(localStorage.getItem(key) ?? 'null') as T | null) ?? empty } catch { return empty }
}
const write = (key: string, value: unknown) => {
  try { localStorage.setItem(key, JSON.stringify(value)) } catch { /* хранилище недоступно или переполнено */ }
}

/** Свежий ответ сохраняем; если нет связи — отдаём сохранённый. Отказ сервера копией не подменяем. */
export async function cached<T>(key: string, load: () => Promise<T>): Promise<T> {
  try {
    const value = await load()
    write(ORDERS, { ...read<Record<string, unknown>>(ORDERS, {}), [key]: value })
    return value
  } catch (e) {
    const saved = read<Record<string, unknown>>(ORDERS, {})[key]
    if (!(e instanceof ApiError) && saved !== undefined) return saved as T
    throw e
  }
}

/** Заказы из списка сохраняем по одному: тогда без связи откроется и тот, на который ещё не заходили. */
export function remember(orders: { id: string }[]) {
  const all = read<Record<string, unknown>>(ORDERS, {})
  for (const o of orders) all[`order:${o.id}`] = o
  write(ORDERS, all)
}

export const saveProfile = (user: User, permissions: string[]) => write(PROFILE, { user, permissions })
export const savedProfile = () => read<{ user: User; permissions: string[] } | null>(PROFILE, null)

export function forgetCourier() {
  try { localStorage.removeItem(ORDERS); localStorage.removeItem(PROFILE) } catch { /* хранилище недоступно */ }
}
