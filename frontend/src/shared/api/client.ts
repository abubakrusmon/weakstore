export class ApiError extends Error {
  constructor(public status: number, public title: string, public code?: string, public errors?: Record<string, string[]>) {
    super(title)
  }
}

let accessToken: string | null = null
let refreshing: Promise<boolean> | null = null
let onSessionExpired: () => void = () => {}

export const tokenStore = {
  get: () => accessToken,
  set: (t: string | null) => { accessToken = t },
  onExpired: (fn: () => void) => { onSessionExpired = fn },
}

const guestKey = 'wk_guest'
export const guestToken = {
  get: () => localStorage.getItem(guestKey),
  set: (t: string) => localStorage.setItem(guestKey, t),
}

function refresh(): Promise<boolean> {
  // один общий запрос на всех, пока он идёт; после завершения слот освобождается
  refreshing ??= (async () => {
    try {
      const r = await fetch('/api/auth/refresh', { method: 'POST', credentials: 'include' })
      if (!r.ok) return false
      const data = await r.json()
      accessToken = data.accessToken ?? null
      return !!accessToken
    } catch { return false }
  })().finally(() => { refreshing = null })
  return refreshing
}

/** optional: токен отправляется, но 401 не считается завершением сессии (для публичных эндпоинтов вроде корзины). */
type Opts = Omit<RequestInit, 'body'> & { body?: unknown; auth?: boolean; optional?: boolean }

export async function api<T = void>(path: string, opts: Opts = {}, retried = false): Promise<T> {
  const { body, auth = true, optional = false, headers, ...rest } = opts
  const h = new Headers(headers)
  if (body !== undefined) h.set('Content-Type', 'application/json')
  if (auth && accessToken) h.set('Authorization', `Bearer ${accessToken}`)
  const g = guestToken.get()
  if (g) h.set('X-Guest-Token', g)

  const res = await fetch(`/api${path}`, { ...rest, headers: h, credentials: 'include', body: body === undefined ? undefined : JSON.stringify(body) })
  const gt = res.headers.get('X-Guest-Token')
  if (gt) guestToken.set(gt)

  if (res.status === 401 && auth && !optional && !retried && !path.startsWith('/auth/')) {
    if (await refresh()) return api<T>(path, opts, true)
    accessToken = null
    onSessionExpired()
  }
  if (!res.ok) {
    let p: { title?: string; detail?: string; code?: string; errors?: Record<string, string[]> } = {}
    try { p = await res.json() } catch { /* пустое тело */ }
    throw new ApiError(res.status, p.detail ?? p.title ?? res.statusText, p.code, p.errors)
  }
  if (res.status === 204) return undefined as T
  const text = await res.text()
  return (text ? JSON.parse(text) : undefined) as T
}

export { refresh as refreshSession }
