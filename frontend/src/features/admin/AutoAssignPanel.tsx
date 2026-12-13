import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { dateTime } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { opsApi } from './opsApi'

export function AutoAssignPanel() {
  const { t } = useI18n()
  const { can } = useAuth()
  const qc = useQueryClient()
  const enabled = can('orders.assign_courier')
  const status = useQuery({ queryKey: ['adm-auto'], queryFn: opsApi.autoAssignStatus, enabled, retry: false, refetchInterval: 30_000 })
  const log = useQuery({ queryKey: ['adm-auto-log'], queryFn: opsApi.autoAssignLog, enabled, retry: false })
  const run = useMutation({
    mutationFn: opsApi.autoAssignRun,
    onSuccess: () => { for (const key of ['adm-auto', 'adm-auto-log', 'adm-live']) void qc.invalidateQueries({ queryKey: [key] }) },
  })
  if (!enabled || !status.data || typeof status.data.waiting !== 'number') return null
  return (
    <section className="adm-panel" aria-label={t('Автоназначение')}>
      <div className="adm-head">
        <div>
          <h2>{t('Автоназначение')}</h2>
          <p className="adm-muted">{status.data.enabled ? t('Включено в настройках') : t('Выключено в настройках')} · {t('ждут курьера: {n}', { n: status.data.waiting })}</p>
        </div>
        <Button disabled={run.isPending} onClick={() => run.mutate()}>{t('Распределить сейчас')}</Button>
      </div>
      {run.data && <p role="status">{t('Назначено: {a}, без курьера: {b}', { a: run.data.assigned, b: run.data.noCourier })}</p>}
      {run.isError && <p role="alert" className="form-error">{messageOf(run.error)}</p>}
      {!!log.data?.items?.length && (
        <details>
          <summary>{t('Последние решения')}</summary>
          <ul className="adm-rows">{log.data.items.map((d) => <li key={d.id}>№{d.orderNumber} — {d.courierName ?? d.summary} <span className="adm-muted">{dateTime(d.createdAt)}</span></li>)}</ul>
        </details>
      )}
    </section>
  )
}
