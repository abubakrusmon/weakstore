import { useSyncExternalStore } from 'react'
import { ApiError, api } from '@/shared/api/client'

/** Состояние связи для панели курьера: плашка «Нет соединения» и экран «Технические работы». */
type Net = { offline: boolean; maintenance: string | null }

const browserOffline = () => typeof navigator !== 'undefined' && navigator.onLine === false
let state: Net = { offline: browserOffline(), maintenance: null }
const listeners = new Set<() => void>()

function set(patch: Partial<Net>) {
  const next = { ...state, ...patch }
  if (next.offline === state.offline && next.maintenance === state.maintenance) return
  state = next
  listeners.forEach((l) => l())
}

function subscribe(listener: () => void) {
  const off = () => set({ offline: true })
  const on = () => set({ offline: false })
  listeners.add(listener)
  window.addEventListener('offline', off)
  window.addEventListener('online', on)
  return () => {
    listeners.delete(listener)
    window.removeEventListener('offline', off)
    window.removeEventListener('online', on)
  }
}

export const useNet = () => useSyncExternalStore(subscribe, () => state)
export const resetNet = () => set({ offline: browserOffline(), maintenance: null })

/** Любой запрос курьера идёт через эту обёртку: она замечает обрыв связи и режим обслуживания. */
export async function tracked<T>(request: Promise<T>): Promise<T> {
  try {
    const result = await request
    set({ offline: false, maintenance: null })
    return result
  } catch (e) {
    if (!(e instanceof ApiError)) set({ offline: true })
    else if (e.status === 503 && e.code === 'maintenance') set({ offline: false, maintenance: e.message })
    else set({ offline: false })
    throw e
  }
}

/** Сигнал отмены по таймауту: зависший запрос не должен оставлять вечную «Загрузку…». */
export function timeout(ms: number): AbortSignal {
  const c = new AbortController()
  window.setTimeout(() => c.abort(), ms)
  return c.signal
}

export const request = <T = void>(path: string, opts: Parameters<typeof api>[1] = {}) =>
  tracked(api<T>(path, { ...opts, signal: timeout(20_000) }))
