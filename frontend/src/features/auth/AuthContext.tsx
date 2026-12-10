import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { refreshSession, tokenStore } from '@/shared/api/client'
import type { AuthResponse, User } from '@/shared/api/types'
import { authApi } from './authApi'
import { homeFor } from './roles'

export type Outcome =
  | { kind: 'done'; to: string }
  | { kind: 'twoFactor'; challengeToken: string }
  | { kind: 'setupTwoFactor' }

interface AuthState {
  status: 'loading' | 'authed' | 'guest'
  user: User | null
  permissions: string[]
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

  const clear = useCallback(() => {
    tokenStore.set(null); setUser(null); setPermissions([]); setStatus('guest')
  }, [])

  const load = useCallback(async () => {
    const me = await authApi.me()
    setUser(me.user); setPermissions(me.permissions); setStatus('authed')
    return me.user
  }, [])

  useEffect(() => {
    tokenStore.onExpired(clear)
    let alive = true
    ;(async () => {
      try {
        if (await refreshSession()) await load()
        else if (alive) setStatus('guest')
      } catch { if (alive) setStatus('guest') }
    })()
    return () => { alive = false }
  }, [clear, load])

  const accept = useCallback(async (r: AuthResponse): Promise<Outcome> => {
    if (r.requiresTwoFactor && r.challengeToken) return { kind: 'twoFactor', challengeToken: r.challengeToken }
    tokenStore.set(r.accessToken)
    if (r.twoFactorSetupRequired) {
      if (r.user) { setUser(r.user); setStatus('authed') }
      return { kind: 'setupTwoFactor' }
    }
    const u = await load()
    return { kind: 'done', to: homeFor(u.type) }
  }, [load])

  const logout = useCallback(async () => {
    try { await authApi.logout() } finally { clear() }
  }, [clear])

  const value = useMemo<AuthState>(() => ({
    status, user, permissions, accept, logout, updateUser: setUser,
    can: (p) => user?.type === 'SuperAdmin' || permissions.includes(p),
  }), [status, user, permissions, accept, logout])

  return <Ctx.Provider value={value}>{children}</Ctx.Provider>
}

export function useAuth(): AuthState {
  const v = useContext(Ctx)
  if (!v) throw new Error('useAuth вне AuthProvider')
  return v
}
