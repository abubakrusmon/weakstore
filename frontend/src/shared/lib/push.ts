import { api } from '@/shared/api/client'

export const pushSupported = () =>
  typeof navigator !== 'undefined' && 'serviceWorker' in navigator && typeof window !== 'undefined' && 'PushManager' in window && 'Notification' in window

export const pushKey = () => api<{ publicKey: string | null }>('/push/public-key', { auth: false })

/** VAPID-ключ приходит в base64url, браузеру нужны байты. */
export function keyBytes(key: string) {
  const base64 = (key + '='.repeat((4 - (key.length % 4)) % 4)).replace(/-/g, '+').replace(/_/g, '/')
  return Uint8Array.from(atob(base64), (c) => c.charCodeAt(0))
}

function sameKey(existing: ArrayBuffer | null | undefined, key: Uint8Array) {
  if (!existing) return true // браузер ключ не отдаёт — считаем прежним
  const bytes = new Uint8Array(existing)
  return bytes.length === key.length && bytes.every((b, i) => b === key[i])
}

const current = async () => (await navigator.serviceWorker.getRegistration('/sw.js'))?.pushManager.getSubscription() ?? null

export const isSubscribed = async () => !!(await current())

export async function subscribe(publicKey: string): Promise<'ok' | 'denied'> {
  if ((await Notification.requestPermission()) !== 'granted') return 'denied'
  await navigator.serviceWorker.register('/sw.js')
  const registration = await navigator.serviceWorker.ready
  const key = keyBytes(publicKey)
  let subscription = await registration.pushManager.getSubscription()
  // Подписку со старым ключом сервер не сможет использовать, а браузер не даст завести вторую.
  if (subscription && !sameKey(subscription.options?.applicationServerKey, key)) {
    await subscription.unsubscribe()
    subscription = null
  }
  subscription ??= await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: key })
  await api('/me/push-subscriptions', { method: 'POST', body: subscription.toJSON() })
  return 'ok'
}

/** Отписка этого устройства; вызывается и при выходе из аккаунта. */
export async function unsubscribe(): Promise<void> {
  if (!pushSupported()) return
  const subscription = await current()
  if (!subscription) return
  try { await api('/me/push-subscriptions', { method: 'DELETE', body: { endpoint: subscription.endpoint }, optional: true }) }
  finally { await subscription.unsubscribe() }
}
