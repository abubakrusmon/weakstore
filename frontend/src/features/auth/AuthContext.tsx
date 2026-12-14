import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { passwordGate, refreshSession, refreshUnreachable, tokenStore } from '@/shared/api/client'
import { forgetCourier, savedProfile, saveProfile } from '@/features/courier/cache'
import type { AuthResponse, User } from '@/shared/api/types'
import { authApi } from './authApi'
import { unsubscribe } from '@/shared/lib/push'
import { homeFor } from './roles'

export type Outcome =
  | { kind: 'done'; to: string }
  | { kind: 'twoFactor'; challengeToken: string }
  | { kind: 'setupTwoFactor' }

interface AuthState {
  status: 'loading' | 'authed' | 'guest'
  user: User | null
  permissions: string[]
  /** Пароль временный: до смены доступна только страница смены пароля. */
  mustChangePassword: boolean
  /** Перечитывает пользователя с сервера (после смены пароля). */
  reload: () => Promise<User>
  /** Принимает ответ входа и возвращает, куда идти дальше. */
  accept: (r: AuthResponse) => Promise<Outcome>
  logout: () => Promise<void>
  /** Обновляет данные пользователя после действий вроде подтверждения email. */
  updateUser: (u: User) => void
  can: (permission: string) => boolean
}

const Ctx = createContext<AuthState | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthState['status']>('loading')
  const [user, setUser] = useState<User | null>(null)
  const [permissions, setPermissions] = useState<string[]>([])
  const [mustChangePassword, setMustChange] = useState(false)

  const clear = useCallback(() => {
    forgetCourier()
    tokenStore.set(null); setUser(null); setPermissions([]); setMustChange(false); setStatus('guest')
  }, [])

  const load = useCallback(async () => {
    const me = await authApi.me()
    setUser(me.user); setPermissions(me.permissions); setMustChange(!!me.mustChangePassword); setStatus('authed')
    if (me.user.type === 'Courier') saveProfile(me.user, me.permissions)
    return me.user
  }, [])

  useEffect(() => {
    tokenStore.onExpired(clear)
    passwordGate.onRequired(() => setMustChange(true))
    let alive = true
    // Курьер без связи: открываем панель по сохранённому профилю. Как только связь вернётся, сервер проверит сессию.
    const offlineOrGuest = () => {
      const saved = refreshUnreachable() ? savedProfile() : null
      if (saved) { setUser(saved.user); setPermissions(saved.permissions); setStatus('authed'); return }
      if (!refreshUnreachable()) forgetCourier()
      setStatus('guest')
    }
    ;(async () => {
      try {
        if (await refreshSession()) await load()
        else if (alive) offlineOrGuest()
      } catch { if (alive) setStatus('guest') }
    })()
    return () => { alive = false }
  }, [clear, load])

  const accept = useCallback(async (r: AuthResponse): Promise<Outcome> => {
    if (r.requiresTwoFactor && r.challengeToken) return { kind: 'twoFactor', challengeToken: r.challengeToken }
    tokenStore.set(r.accessToken)
    if (r.twoFactorSetupRequired) {
      if (r.user) { setUser(r.user); setMustChange(!!r.mustChangePassword); setStatus('authed') }
      return { kind: 'setupTwoFactor' }
    }
    const u = await load()
    return { kind: 'done', to: homeFor(u.type) }
  }, [load])

  const logout = useCallback(async () => {
    // Отписываем устройство, пока токен ещё действует; неудача выходу не мешает.
    try { await unsubscribe() } catch { /* push не важнее выхода */ }
    try { await authApi.logout() } finally { clear() }
  }, [clear])

  const value = useMemo<AuthState>(() => ({
    status, user, permissions, mustChangePassword, reload: load, accept, logout, updateUser: setUser,
    can: (p) => user?.type === 'SuperAdmin' || permissions.includes(p),
  }), [status, user, permissions, mustChangePassword, load, accept, logout])

  return <Ctx.Provider value={value}>{children}</Ctx.Provider>
}

export function useAuth(): AuthState {
  const v = useContext(Ctx)
  if (!v) throw new Error('useAuth вне AuthProvider')
  return v
}
