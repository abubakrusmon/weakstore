import { useEffect, useState } from 'react'
import { Link, NavLink, Outlet } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { useAuth } from '@/features/auth/AuthContext'
import { Icon } from '@/features/admin/icons'
import { LangMenu } from '@/app/LangMenu'
import { useTheme } from '@/shared/lib/theme'
import { Logo } from '@/shared/ui/Logo'
import { courierApi, stateLabel } from './courierApi'
import { resetNet, useNet } from './net'
import './courier.css'
import { useI18n } from '@/shared/i18n/I18n'
import '@/shared/ui/panel.css'
import { useStore } from '@/shared/config/useStore'
import { OfflineBar } from './OfflineBar'

const PING_MS = 45_000
const GEO_HINT_KEY = 'wk_geo_hint'
const PERMISSION_DENIED = 1

/** Пока курьер на смене, раз в ~45 секунд отправляем геопозицию. Об отказе в доступе подсказываем один раз. */
function useLocationPing(active: boolean, onDenied: () => void) {
  useEffect(() => {
    if (!active || typeof navigator === 'undefined' || !navigator.geolocation) return
    const ping = () => navigator.geolocation.getCurrentPosition(
      (p) => { void courierApi.location(p.coords.latitude, p.coords.longitude, p.coords.accuracy).catch(() => undefined) },
      (e) => { if (e.code === PERMISSION_DENIED) onDenied() },
      { enableHighAccuracy: true, maximumAge: 20_000, timeout: 15_000 },
    )
    ping()
    const id = window.setInterval(ping, PING_MS)
    return () => window.clearInterval(id)
  }, [active, onDenied])
}

const hintSeen = () => { try { return localStorage.getItem(GEO_HINT_KEY) === '1' } catch { return false } }
const rememberHint = () => { try { localStorage.setItem(GEO_HINT_KEY, '1') } catch { /* хранилище недоступно */ } }

export function CourierLayout() {
  const { t } = useI18n()
  const { user } = useAuth()
  const qc = useQueryClient()
  // Без сети запрос должен сразу падать с ошибкой, а не «висеть на паузе» с вечной загрузкой.
  useState(() => qc.setQueryDefaults(['courier'], { networkMode: 'always', refetchOnReconnect: true }))
  const net = useNet()
  const [geoHint, setGeoHint] = useState(false)
  const { theme, toggle } = useTheme()
  const [onDenied] = useState(() => () => { if (!hintSeen()) { rememberHint(); setGeoHint(true) } })
  useEffect(() => resetNet, [])
  // Панель курьера можно поставить на телефон как приложение: манифест подключаем только здесь.
  useEffect(() => {
    const link = document.createElement('link')
    link.rel = 'manifest'
    link.href = '/courier.webmanifest'
    document.head.appendChild(link)
    if ('serviceWorker' in navigator) {
      void navigator.serviceWorker.register('/sw.js')?.catch(() => undefined)
      // Отдаём уже загруженные файлы приложения: без них первый запуск без связи не откроется.
      void navigator.serviceWorker.ready?.then((reg) => reg.active?.postMessage({
        cache: [`${location.origin}/`, ...performance.getEntriesByType('resource').map((e) => e.name).filter((n) => n.includes('/assets/'))],
      }))
    }
    return () => link.remove()
  }, [])
  const shift = useQuery({ queryKey: ['courier', 'shift'], queryFn: courierApi.shift, refetchInterval: 60_000 })
  const state = shift.data?.status ?? 'OffShift'
  useLocationPing(state !== 'OffShift', onDenied)
  const feed = useQuery({ queryKey: ['courier', 'notifications'], queryFn: courierApi.notifications, refetchInterval: 30_000 })
  const unread = feed.data?.unread ?? 0
  const { name } = useStore()
  useEffect(() => { document.title = `${name} — ${t('Курьер')}` }, [name, t])

  const tab = (to: string, label: string, icon: string, end = false) => (
    <NavLink to={to} end={end} className={({ isActive }) => 'cr-tab' + (isActive ? ' active' : '')}>
      <Icon name={icon} size={22} /><span>{t(label)}</span>
    </NavLink>
  )

  return (
    <div className="cr">
      <header className="cr-top">
        <div>
          <Logo className="cr-brand" />
          <span className="cr-who">{user?.name}</span>
        </div>
        <div className="cr-top-side">
          <span className={'cr-chip s-' + state} role="status">{t(stateLabel[state])}</span>
          <button type="button" className="cr-theme" aria-label={theme === 'dark' ? t('Включить светлую тему') : t('Включить тёмную тему')} onClick={toggle}>
            <span key={theme}><Icon name={theme === 'dark' ? 'sun' : 'moon'} size={22} /></span>
          </button>
          <LangMenu />
          <Link to="/courier/notifications" className="cr-bell" aria-label={unread ? t('Уведомления, непрочитанных: {n}', { n: unread }) : t('Уведомления')}>
            <Icon name="bell" size={22} />
            {unread > 0 && <b aria-hidden="true">{unread > 99 ? '99+' : unread}</b>}
          </Link>
        </div>
      </header>
      {net.offline && <p className="cr-offline" role="alert">{t('Нет соединения')}</p>}
      <main className="cr-main">
        <OfflineBar />
        {geoHint && (
          <div className="cr-note" role="status">
            {t('Нет доступа к геопозиции: диспетчер не видит, где вы. Разрешите «Местоположение» для этого сайта в настройках браузера и обновите страницу.')}
            <button type="button" className="cr-link" onClick={() => setGeoHint(false)}>{t('Понятно')}</button>
          </div>
        )}
        {net.maintenance != null ? (
          <section className="cr-box" aria-label={t('Технические работы')}>
            <h1 className="cr-h">{t('Технические работы')}</h1>
            <p className="cr-muted">{net.maintenance}</p>
            <Button full onClick={() => { resetNet(); void qc.resetQueries({ queryKey: ['courier'] }) }}>{t('Повторить')}</Button>
          </section>
        ) : <Outlet />}
      </main>
      <nav className="cr-nav" aria-label={t('Разделы курьера')}>
        {tab('/courier', t('Заказы'), 'orders', true)}
        {tab('/courier/route', t('Маршрут'), 'route')}
        {tab('/courier/chat', t('Чат'), 'chat')}
        {tab('/courier/shift', t('Смена'), 'today')}
        {tab('/courier/stats', t('Итоги'), 'money')}
      </nav>
    </div>
  )
}
