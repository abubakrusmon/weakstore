/** Очередь действий курьера, нажатых без связи: хранится на телефоне и отправляется по порядку. */
import { useSyncExternalStore } from 'react'
import { ApiError, api } from '@/shared/api/client'
import type { CourierOrder, StatusAction, StatusExtra } from './courierApi'

export interface Pending { userId: string; orderId: string; number: number; status: StatusAction; extra: StatusExtra }
interface State { queue: Pending[]; failed: string[] }

const KEY = 'wk_courier_queue'
const read = (): Pending[] => {
  try {
    const v: unknown = JSON.parse(localStorage.getItem(KEY) ?? '[]')
    return Array.isArray(v) ? (v as Pending[]) : []
  } catch { return [] }
}
let state: State = { queue: read(), failed: [] }
const listeners = new Set<() => void>()
function set(next: State) {
  state = next
  try { localStorage.setItem(KEY, JSON.stringify(next.queue)) } catch { /* хранилище недоступно */ }
  listeners.forEach((l) => l())
}
const subscribe = (l: () => void) => { listeners.add(l); return () => { listeners.delete(l) } }
export const useOffline = () => useSyncExternalStore(subscribe, () => state)
export const dismissFailed = () => set({ ...state, failed: [] })

export function enqueue(item: Pending) {
  // Повторное нажатие той же кнопки заменяет прежнюю запись, а не дублирует её.
  const rest = state.queue.filter((x) => !(x.orderId === item.orderId && x.status === item.status))
  set({ ...state, queue: [...rest, item] })
}

/** Как заказ выглядит после действия, пока сервер о нём не знает. Вручение так не показываем: код проверяет сервер. */
export function optimistic(o: CourierOrder, status: StatusAction): CourierOrder {
  if (status === 'picked_up') return { ...o, status: 'PickedUp' }
  if (status === 'on_the_way') return { ...o, status: 'OnTheWay' }
  if (status === 'arrived') return { ...o, arrivedAt: new Date().toISOString() }
  return o
}

/** Накладывает ещё не отправленные действия на заказ из копии, чтобы статус не откатывался назад. */
export const pendingOn = (orderId: string, o: CourierOrder) =>
  state.queue.filter((x) => x.orderId === orderId).reduce((acc, x) => optimistic(acc, x.status), o)

let flushing = false
/** Отправляет свои действия по порядку. Нет связи — останавливается; отказ сервера — убирает и показывает причину. */
export async function flush(userId: string): Promise<number> {
  if (flushing) return 0
  flushing = true
  let sent = 0
  try {
    for (const item of state.queue.filter((x) => x.userId === userId)) {
      try {
        await api(`/courier/orders/${item.orderId}/status`, { method: 'POST', body: { status: item.status, ...item.extra } })
        sent++
        set({ ...state, queue: state.queue.filter((x) => x !== item) })
      } catch (e) {
        if (!(e instanceof ApiError) || e.status >= 500 || e.status === 401) break
        set({ queue: state.queue.filter((x) => x !== item), failed: [...state.failed, `№${item.number}: ${e.title}`] })
      }
    }
  } finally { flushing = false }
  return sent
}
