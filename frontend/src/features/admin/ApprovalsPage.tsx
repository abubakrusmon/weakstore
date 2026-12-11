import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { dateTime } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { superApi, type Approval, type ApprovalStatus } from './superApi'
import { FormError, QueryState } from './ui'
import { Empty } from '@/shared/ui/Empty'

const statuses: [ApprovalStatus | '', string][] = [['Pending', 'Ждут решения'], ['Approved', 'Одобренные'], ['Rejected', 'Отклонённые'], ['', 'Все']]

/** Тело запроса приходит как {key, payload}; показываем только содержимое. */
function details(json: string) {
  try {
    const parsed = JSON.parse(json)
    return Object.entries(parsed.payload ?? parsed).map(([k, v]) => `${k}: ${typeof v === 'object' ? JSON.stringify(v) : v}`).join(', ')
  } catch { return json }
}

export function ApprovalsPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [status, setStatus] = useState<ApprovalStatus | ''>('Pending')
  const [comments, setComments] = useState<Record<string, string>>({})
  const q = useQuery({ queryKey: ['adm-approvals', status], queryFn: () => superApi.approvals(status), retry: false, refetchInterval: 60_000 })
  const decide = useMutation({
    mutationFn: (v: { id: string; approve: boolean }) => superApi.decide(v.id, v.approve, comments[v.id]?.trim() || null),
    onSettled: () => void qc.invalidateQueries({ queryKey: ['adm-approvals'] }),
  })
  const ask = (a: Approval, approve: boolean) => {
    if (window.confirm(t(approve ? 'Одобрить запрос «{name}»?' : 'Отклонить запрос «{name}»?', { name: a.action }))) decide.mutate({ id: a.id, approve })
  }
  return (
    <>
      <h1>{t('Запросы на подтверждение')}</h1>
      <div className="adm-seg" role="group" aria-label={t('Статус')}>
        {statuses.map(([value, label]) => <button key={label} type="button" className={status === value ? 'on' : ''} aria-pressed={status === value} onClick={() => setStatus(value)}>{t(label)}</button>)}
      </div>
      <FormError text={decide.isError ? messageOf(decide.error) : ''} />
      <QueryState q={q} />
      {q.data?.length === 0 && <Empty icon="alert">{t('Запросов нет.')}</Empty>}
      <div className="adm-list">
        {q.data?.map((a) => (
          <section key={a.id} className="adm-panel" aria-label={`${a.action}, ${a.requestedByName ?? ''}`}>
            <div className="adm-head"><h2>{a.action}</h2><span className={'pill ' + (a.status === 'Approved' ? 'ok' : a.status === 'Rejected' ? 'bad' : 'warn')}>{t(statuses.find((s) => s[0] === a.status)?.[1] ?? a.status)}</span></div>
            <p className="adm-muted">{a.requestedByName ?? '—'} · {dateTime(a.createdAt)}</p>
            <p>{details(a.payloadJson)}</p>
            {a.decisionComment && <p className="adm-muted">{t('Комментарий:')} {a.decisionComment}</p>}
            {a.status === 'Pending' && (
              <div className="adm-inline">
                <input aria-label={t('Комментарий к решению')} placeholder={t('Комментарий')} value={comments[a.id] ?? ''} onChange={(e) => setComments({ ...comments, [a.id]: e.target.value })} />
                <button type="button" className="adm-linkbtn" disabled={decide.isPending} onClick={() => ask(a, true)}>{t('Одобрить')}</button>
                <button type="button" className="adm-linkbtn" disabled={decide.isPending} onClick={() => ask(a, false)}>{t('Отклонить')}</button>
              </div>
            )}
          </section>
        ))}
      </div>
    </>
  )
}
