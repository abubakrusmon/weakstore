import { afterEach, describe, expect, it, vi } from 'vitest'
import { pushKey, subscribe } from './push'

afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); delete (navigator as { serviceWorker?: unknown }).serviceWorker })

// Настоящий формат ключа VAPID: несжатая точка P-256 (65 байт, первый — 0x04) в base64url.
const bytes = Uint8Array.from({ length: 65 }, (_, i) => (i === 0 ? 4 : (i * 7) % 256))
const publicKey = btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')

function browser(existing: { key: Uint8Array } | null) {
  const posted: unknown[] = []
  const unsubscribed = vi.fn()
  const created = { toJSON: () => ({ endpoint: 'https://fcm.googleapis.com/x', keys: { p256dh: 'p', auth: 'a' } }) }
  const subscribeSpy = vi.fn(async () => created)
  const old = existing && { options: { applicationServerKey: existing.key.buffer }, unsubscribe: unsubscribed, toJSON: created.toJSON }
  const registration = { pushManager: { getSubscription: async () => old, subscribe: subscribeSpy } }
  Object.defineProperty(navigator, 'serviceWorker', { configurable: true, value: { register: async () => registration, ready: Promise.resolve(registration) } })
  vi.stubGlobal('Notification', { requestPermission: async () => 'granted' })
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (url, init) => {
    if (init?.body) posted.push(JSON.parse(String(init.body)))
    return new Response(JSON.stringify(String(url).endsWith('/push/public-key') ? { publicKey } : {}))
  })
  return { posted, subscribeSpy, unsubscribed }
}

describe('push с настоящим ключом', () => {
  it('берёт открытый ключ и подписывает браузер с его 65 байтами', async () => {
    const b = browser(null)
    expect((await pushKey()).publicKey).toBe(publicKey)
    expect(await subscribe(publicKey)).toBe('ok')
    expect(b.subscribeSpy).toHaveBeenCalledWith({ userVisibleOnly: true, applicationServerKey: bytes })
    expect(b.posted).toEqual([{ endpoint: 'https://fcm.googleapis.com/x', keys: { p256dh: 'p', auth: 'a' } }])
  })

  it('прежнюю подписку с тем же ключом не пересоздаёт', async () => {
    const b = browser({ key: bytes })
    await subscribe(publicKey)
    expect(b.subscribeSpy).not.toHaveBeenCalled()
    expect(b.unsubscribed).not.toHaveBeenCalled()
  })

  it('после смены ключа подписывается заново', async () => {
    const b = browser({ key: new Uint8Array(65) })
    await subscribe(publicKey)
    expect(b.unsubscribed).toHaveBeenCalled()
    expect(b.subscribeSpy).toHaveBeenCalled()
  })
})
