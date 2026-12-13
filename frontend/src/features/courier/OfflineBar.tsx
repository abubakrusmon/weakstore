import { useEffect } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { useI18n } from '@/shared/i18n/I18n'
import { dismissFailed, flush, useOffline } from './offline'

/** Неотправленные действия: пробуем отправить сразу, при появлении связи и раз в 15 секунд. */
export function OfflineBar() {
  const { t } = useI18n()
  const { user } = useAuth()
  const qc = useQueryClient()
  const { queue, failed } = useOffline()
  const userId = user?.id ?? ''
  const waiting = queue.filter((x) => x.userId === userId).length

  useEffect(() => {
    if (!userId || waiting === 0) return
    const send = () => { void flush(userId).then((n) => { if (n > 0) void qc.invalidateQueries({ queryKey: ['courier'] }) }) }
    send()
    window.addEventListener('online', send)
    const id = window.setInterval(send, 15_000)
    return () => { window.removeEventListener('online', send); window.clearInterval(id) }
  }, [userId, waiting, qc])

  return (
    <>
      {waiting > 0 && <p className="cr-offline" role="status">{t('Неотправленных действий: {n}. Отправим, когда появится связь.', { n: waiting })}</p>}
      {failed.length > 0 && (
        <div className="cr-note" role="alert">
          {t('Сервер не принял действие:')} {failed.join('; ')}
          <button type="button" className="cr-link" onClick={dismissFailed}>{t('Понятно')}</button>
        </div>
      )}
    </>
  )
}
