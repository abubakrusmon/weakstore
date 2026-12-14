/**
 * Всё, что отличает один магазин от другого, — здесь. Это значения по умолчанию:
 * название, город, адрес, часы и контакты супер-админ меняет в настройках, и они приходят с сервера (/store/info).
 */
export interface StoreConfig {
  name: string
  city: string
  /** Подпись валюты в ценах; переводится словарём. */
  currency: string
  /** Смещение местного времени от UTC, часов. */
  utcOffsetHours: number
  phone: string
  email: string
  address: string
  workingHours: string
}

export const defaultStore: Readonly<StoreConfig> = {
  name: 'WeakStore', city: 'Душанбе', currency: 'сом.', utcOffsetHours: 5,
  phone: '', email: '', address: '', workingHours: '',
}

/** Действующие значения — для функций вне React (форматирование цен и времени). */
export const store: StoreConfig = { ...defaultStore }

export interface StoreInfo {
  companyName?: string; city?: string; phone?: string; email?: string; address?: string; workingHours?: string; utcOffsetHours?: number
}

/** Пустое или отсутствующее значение с сервера не затирает значение по умолчанию. */
export function applyStoreInfo(i: StoreInfo | undefined): StoreConfig {
  Object.assign(store, defaultStore, {
    name: i?.companyName || defaultStore.name,
    city: i?.city || defaultStore.city,
    phone: i?.phone ?? '',
    email: i?.email ?? '',
    address: i?.address ?? '',
    workingHours: i?.workingHours ?? '',
    utcOffsetHours: i?.utcOffsetHours ?? defaultStore.utcOffsetHours,
  })
  return { ...store }
}
