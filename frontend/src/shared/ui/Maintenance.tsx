import { useEffect, useSyncExternalStore, type ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { maintenanceStore } from '@/shared/api/client'
import { useI18n } from '@/shared/i18n/I18n'
import { Button } from './Button'

/** Вместо содержимого показывает «Технические работы», если сервер ответил 503 maintenance. */
export function MaintenanceGate({ children, off }: { children: ReactNode; off?: boolean }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const message = useSyncExternalStore(maintenanceStore.subscribe, maintenanceStore.get)
  // Уходя из панели, забываем состояние: в другой части сайта проверим заново.
  useEffect(() => () => maintenanceStore.set(null), [])
  if (message === null || off) return <>{children}</>
  return (
    <section className="maintenance" aria-labelledby="maintenance-title">
      <h1 id="maintenance-title">{t('Технические работы')}</h1>
      <p>{message}</p>
      <Button onClick={() => { maintenanceStore.set(null); void qc.resetQueries() }}>{t('Повторить')}</Button>
    </section>
  )
}
