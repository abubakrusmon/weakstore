import { useSyncExternalStore } from 'react'

/** Товары для сравнения (не больше четырёх) живут в этом браузере. */
export interface CompareItem { slug: string; name: string }
export const COMPARE_MAX = 4
const KEY = 'wk_compare'

const parse = (raw: string | null): CompareItem[] => {
  try {
    const v: unknown = JSON.parse(raw ?? '[]')
    return Array.isArray(v) ? (v as CompareItem[]).slice(0, COMPARE_MAX) : []
  } catch { return [] }
}
let cache: { raw: string | null; list: CompareItem[] } = { raw: null, list: [] }
const snapshot = () => {
  let raw: string | null = null
  try { raw = localStorage.getItem(KEY) } catch { /* хранилище недоступно */ }
  if (raw !== cache.raw) cache = { raw, list: parse(raw) }
  return cache.list
}
const listeners = new Set<() => void>()
const subscribe = (l: () => void) => { listeners.add(l); return () => { listeners.delete(l) } }
const write = (list: CompareItem[]) => {
  try { localStorage.setItem(KEY, JSON.stringify(list)) } catch { /* ignore */ }
  listeners.forEach((l) => l())
}

export function useCompare() {
  const list = useSyncExternalStore(subscribe, snapshot)
  return {
    list,
    has: (slug: string) => list.some((x) => x.slug === slug),
    toggle: (item: CompareItem) => write(list.some((x) => x.slug === item.slug) ? list.filter((x) => x.slug !== item.slug) : [...list, item].slice(-COMPARE_MAX)),
    remove: (slug: string) => write(list.filter((x) => x.slug !== slug)),
    clear: () => write([]),
  }
}
