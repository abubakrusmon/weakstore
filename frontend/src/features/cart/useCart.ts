import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { cartApi, type Cart } from './cartApi'

/** Корзина живёт по ключу пользователя: после входа/выхода запрос выполняется заново. */
export function useCart() {
  const { user } = useAuth()
  const key = ['cart', user?.id ?? 'guest'] as const
  const qc = useQueryClient()
  const query = useQuery({ queryKey: key, queryFn: cartApi.get, retry: false })
  const set = (cart: Cart) => qc.setQueryData(key, cart)
  return { ...query, cart: query.data, set }
}

export const cartCount = (cart?: Cart) => cart?.items.reduce((s, i) => s + i.quantity, 0) ?? 0
