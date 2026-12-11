import { useEffect } from 'react'
import { useQueryClient, type QueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { startHub } from './hub'

/** Первые элементы ключей запросов, которые устаревают после события. */
const ORDER_KEYS = [['order'], ['orders'], ['adm-orders'], ['adm-order'], ['adm-live'], ['adm-dashboard'], ['courier', 'orders'], ['courier', 'order'], ['courier', 'route']]
const NOTIFICATION_KEYS = [['courier', 'notifications'], ['courier', 'orders'], ['adm-approvals']]
/** Точки приходят от каждого курьера — диспетчерскую не перечитываем чаще. */
const LOCATION_PAUSE_MS = 3000

const invalidate = (qc: QueryClient, keys: unknown[][]) => keys.forEach((queryKey) => void qc.invalidateQueries({ queryKey }))

/**
 * Живые обновления через SignalR. Это только ускорение: опрос на страницах остаётся,
 * поэтому без соединения всё работает, просто обновляется реже.
 */
export function Realtime() {
  const { status, user, can, mustChangePassword } = useAuth()
  const qc = useQueryClient()
  // С временным паролем сервер хабы не открывает.
  const id = status === 'authed' && !mustChangePassword ? user?.id : undefined
  const dispatcher = (user?.type === 'Admin' || user?.type === 'SuperAdmin') && can('couriers.view')

  useEffect(() => {
    if (!id) return
    let paused: number | undefined
    const stops = [
      startHub('/hubs/orders', { orderChanged: () => invalidate(qc, ORDER_KEYS) }),
      startHub('/hubs/notifications', {
        notification: () => invalidate(qc, NOTIFICATION_KEYS),
        chatMessage: (m) => {
          const courierId = (m as { courierId?: string } | undefined)?.courierId
          invalidate(qc, [courierId ? ['adm-chat', courierId] : ['adm-chat'], ['adm-chats'], ['courier', 'chat']])
        },
      }),
      ...(dispatcher ? [startHub('/hubs/tracking', {
        courierLocation: () => {
          paused ??= window.setTimeout(() => { paused = undefined; invalidate(qc, [['adm-live']]) }, LOCATION_PAUSE_MS)
        },
      })] : []),
    ]
    return () => { window.clearTimeout(paused); stops.forEach((stop) => stop()) }
  }, [id, dispatcher, qc])

  return null
}
