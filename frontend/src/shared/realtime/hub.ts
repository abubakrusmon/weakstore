import { ApiError, refreshSession, sessionExpired, tokenStore } from '@/shared/api/client'

export type Handlers = Record<string, (payload?: unknown) => void>

const RETRY_MS = [5000, 15_000, 60_000]

// Библиотека грузится только после входа, один раз на все хабы.
let library: Promise<typeof import('@microsoft/signalr')> | undefined
const load = () => (library ??= import('@microsoft/signalr'))

/** Подключает хаб и держит соединение; возвращает функцию остановки. */
export function startHub(url: string, handlers: Handlers): () => void {
  let stopped = false
  let timer: number | undefined
  let attempt = 0
  let stop: () => void = () => {}

  const again = () => {
    if (stopped) return
    window.clearTimeout(timer)
    timer = window.setTimeout(() => void connect(), RETRY_MS[Math.min(attempt++, RETRY_MS.length - 1)])
  }

  const connect = async () => {
    try {
      const signalr = await load()
      if (stopped) return
      const connection = new signalr.HubConnectionBuilder()
        .withUrl(url, { accessTokenFactory: () => tokenStore.get() ?? '' })
        .withAutomaticReconnect()
        .configureLogging(signalr.LogLevel.None)
        .build()
      for (const [event, handler] of Object.entries(handlers)) connection.on(event, handler)
      // Сервер может сам закрыть соединение (блокировка, смена прав): пробуем заново.
      connection.onclose((error) => { if (error) again() })
      stop = () => void connection.stop()
      await connection.start()
      attempt = 0
    } catch (e) {
      if (stopped) return
      // Подключение отклонено: возможно, истёк токен. Не обновляется — отправляем на вход.
      const status = (e as { statusCode?: number } | undefined)?.statusCode ?? (e instanceof ApiError ? e.status : undefined)
      if (status === 401 || /\b401\b/.test(String((e as Error)?.message ?? ''))) {
        if (!(await refreshSession())) { sessionExpired(); return }
      }
      again()
    }
  }

  void connect()
  return () => { stopped = true; window.clearTimeout(timer); stop() }
}
