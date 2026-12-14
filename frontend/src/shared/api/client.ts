export class ApiError extends Error {
  constructor(public status: number, public title: string, public code?: string, public errors?: Record<string, string[]>) {
    super(title)
  }
}

let accessToken: string | null = null
let refreshing: Promise<boolean> | null = null
let onSessionExpired: () => void = () => {}

// ---------- Временный пароль: сервер отвечает 403 password_change_required на всё, кроме входа и смены ----------
let onPasswordChangeRequired: () => void = () => {}
export const passwordGate = { onRequired: (fn: () => void) => { onPasswordChangeRequired = fn } }

export const sessionExpired = () => { accessToken = null; onSessionExpired() }

export const tokenStore = {
  get: () => accessToken,
  set: (t: string | null) => { accessToken = t },
  onExpired: (fn: () => void) => { onSessionExpired = fn },
}

// ---------- Режим обслуживания: 503 с кодом maintenance от любого запроса ----------
let maintenance: string | null = null
const maintenanceListeners = new Set<() => void>()
export const maintenanceStore = {
  get: () => maintenance,
  set: (message: string | null) => {
    if (message === maintenance) return
    maintenance = message
    maintenanceListeners.forEach((l) => l())
  },
  subscribe: (l: () => void) => { maintenanceListeners.add(l); return () => { maintenanceListeners.delete(l) } },
}

const guestKey = 'wk_guest'
export const guestToken = {
  get: () => localStorage.getItem(guestKey),
  set: (t: string) => localStorage.setItem(guestKey, t),
}

/** Последнее обновление сессии не дошло до сервера (нет связи), а не было отклонено. */
let unreachable = false
export const refreshUnreachable = () => unreachable

function refresh(): Promise<boolean> {
  // один общий запрос на всех, пока он идёт; после завершения слот освобождается
  refreshing ??= (async () => {
    try {
      unreachable = false
      const r = await fetch('/api/auth/refresh', { method: 'POST', credentials: 'include' })
      if (!r.ok) { unreachable = r.status >= 500; return false }
      const data = await r.json()
      accessToken = data.accessToken ?? null
      return !!accessToken
    } catch { unreachable = true; return false }
  })().finally(() => { refreshing = null })
  return refreshing
}

/** optional: токен отправляется, но 401 не считается завершением сессии (для публичных эндпоинтов вроде корзины). */
type Opts = Omit<RequestInit, 'body'> & { body?: unknown; auth?: boolean; optional?: boolean }
type SendOpts = RequestInit & { auth?: boolean; optional?: boolean }

/** Общая часть всех запросов: токен, повтор после обновления токена, разбор ошибок. */
async function send(path: string, opts: SendOpts, retried = false): Promise<Response> {
  const { auth = true, optional = false, headers, ...rest } = opts
  const h = new Headers(headers)
  if (auth && accessToken) h.set('Authorization', `Bearer ${accessToken}`)
  const g = guestToken.get()
  if (g) h.set('X-Guest-Token', g)

  const res = await fetch(`/api${path}`, { ...rest, headers: h, credentials: 'include' })
  const gt = res.headers.get('X-Guest-Token')
  if (gt) guestToken.set(gt)

  if (res.status === 401 && auth && !optional && !retried && !path.startsWith('/auth/')) {
    if (await refresh()) return send(path, opts, true)
    accessToken = null
    onSessionExpired()
  }
  if (!res.ok) {
    let p: { title?: string; detail?: string; code?: string; errors?: Record<string, string[]> } = {}
    try { p = await res.json() } catch { /* пустое тело */ }
    const error = new ApiError(res.status, p.detail ?? p.title ?? res.statusText, p.code, p.errors)
    if (res.status === 503 && p.code === 'maintenance') maintenanceStore.set(error.message)
    if (res.status === 403 && p.code === 'password_change_required') onPasswordChangeRequired()
    throw error
  }
  return res
}

async function parse<T>(res: Response): Promise<T> {
  if (res.status === 204) return undefined as T
  const text = await res.text()
  return (text ? JSON.parse(text) : undefined) as T
}

export async function api<T = void>(path: string, opts: Opts = {}): Promise<T> {
  const { body, headers, ...rest } = opts
  const h = new Headers(headers)
  if (body !== undefined) h.set('Content-Type', 'application/json')
  return parse<T>(await send(path, { ...rest, headers: h, body: body === undefined ? undefined : JSON.stringify(body) }))
}

/** Отправка файла (multipart, поле `file`). */
export async function apiUpload<T = void>(path: string, file: Blob, name?: string, signal?: AbortSignal): Promise<T> {
  const fd = new FormData()
  fd.append('file', file, name ?? (file as File).name ?? 'file')
  return parse<T>(await send(path, { method: 'POST', body: fd, signal }))
}

/** Скачать файл с токеном и сохранить его на устройстве. */
export async function download(path: string, fallbackName: string): Promise<void> {
  const res = await send(path, {})
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)/i.exec(res.headers.get('Content-Disposition') ?? '')
  const url = URL.createObjectURL(await res.blob())
  const a = document.createElement('a')
  a.href = url
  a.download = match ? decodeURIComponent(match[1]) : fallbackName
  document.body.appendChild(a)
  a.click()
  a.remove()
  window.setTimeout(() => URL.revokeObjectURL(url), 1000)
}

export { refresh as refreshSession }
