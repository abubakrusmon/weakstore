import { useEffect } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { Icon } from '@/features/admin/icons'
import { courierApi, stateLabel } from './courierApi'
import './courier.css'

const PING_MS = 45_000

/** Пока курьер на смене, раз в ~45 секунд отправляем геопозицию. Ошибки (нет разрешения, нет связи) молча пропускаем. */
function useLocationPing(active: boolean) {
  useEffect(() => {
    if (!active || typeof navigator === 'undefined' || !navigator.geolocation) return
    const ping = () => navigator.geolocation.getCurrentPosition(
      (p) => { void courierApi.location(p.coords.latitude, p.coords.longitude).catch(() => undefined) },
      () => undefined,
      { enableHighAccuracy: true, maximumAge: 20_000, timeout: 15_000 },
    )
    ping()
    const id = window.setInterval(ping, PING_MS)
    return () => window.clearInterval(id)
  }, [active])
}

export function CourierLayout() {
  const { user } = useAuth()
  const shift = useQuery({ queryKey: ['courier', 'shift'], queryFn: courierApi.shift, refetchInterval: 60_000 })
  const state = shift.data?.status ?? 'OffShift'
  useLocationPing(state !== 'OffShift')
  useEffect(() => { document.title = 'WeakStore — курьер' }, [])

  const tab = (to: string, label: string, icon: string, end = false) => (
    <NavLink to={to} end={end} className={({ isActive }) => 'cr-tab' + (isActive ? ' active' : '')}>
      <Icon name={icon} size={22} /><span>{label}</span>
    </NavLink>
  )

  return (
    <div className="cr">
      <header className="cr-top">
        <div>
          <strong className="cr-brand">WeakStore</strong>
          <span className="cr-who">{user?.name}</span>
        </div>
        <span className={'cr-chip s-' + state} role="status">{stateLabel[state]}</span>
      </header>
      <main className="cr-main"><Outlet /></main>
      <nav className="cr-nav" aria-label="Разделы курьера">
        {tab('/courier', 'Заказы', 'orders', true)}
        {tab('/courier/shift', 'Смена', 'today')}
        {tab('/courier/stats', 'Итоги', 'money')}
      </nav>
    </div>
  )
}
