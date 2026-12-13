import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { dateTime } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { opsApi } from './opsApi'
import { QueryState } from './ui'

/** Где сейчас вошёл администратор. */
export function AdminSessions({ admin, onClose }: { admin: { id: string; name: string }; onClose: () => void }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['adm-sessions', admin.id], queryFn: () => opsApi.sessions(admin.id), retry: false })
  const end = useMutation({ mutationFn: () => opsApi.endSessions(admin.id), onSuccess: () => void qc.invalidateQueries({ queryKey: ['adm-sessions', admin.id] }) })
  return (
    <section className="adm-panel" aria-label={t('Сессии: {name}', { name: admin.name })}>
      <div className="adm-head"><h2>{t('Сессии: {name}', { name: admin.name })}</h2><button type="button" className="adm-linkbtn" onClick={onClose}>{t('Закрыть')}</button></div>
      <QueryState q={q} />
      {end.isError && <p role="alert" className="form-error">{messageOf(end.error)}</p>}
      {q.data && (q.data.length === 0 ? <p className="adm-muted">{t('Активных сессий нет.')}</p> : (
        <>
          <ul className="adm-rows">{q.data.map((s) => <li key={s.id}>{s.device ?? t('Неизвестное устройство')} <span className="adm-muted">{s.ip ?? ''} · {dateTime(s.createdAt)}</span></li>)}</ul>
          <span className="adm-inline"><Button variant="secondary" disabled={end.isPending} onClick={() => { if (window.confirm(t('Завершить все сессии?'))) end.mutate() }}>{t('Завершить все')}</Button></span>
        </>
      ))}
    </section>
  )
}
