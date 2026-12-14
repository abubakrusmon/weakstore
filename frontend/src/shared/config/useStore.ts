import { useMemo } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { api } from '@/shared/api/client'
import { applyStoreInfo, type StoreConfig, type StoreInfo } from './store'

/** Данные магазина. Сервер отдаёт их только вошедшим — гость видит значения по умолчанию. */
export function useStore(): StoreConfig {
  const { status } = useAuth()
  const q = useQuery({
    queryKey: ['store-info'],
    queryFn: async () => (await api<StoreInfo | undefined>('/store/info', { optional: true })) ?? null,
    enabled: status === 'authed',
    retry: false,
    staleTime: 5 * 60_000,
  })
  return useMemo(() => applyStoreInfo(q.data ?? undefined), [q.data])
}
