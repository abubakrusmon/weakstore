import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { dateTime } from '@/shared/lib/format'
import { adminApi } from './adminApi'
import { superApi } from './superApi'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'

export function AuditPage() {
  const { t } = useI18n()
  const [action, setAction] = useState('')
  const [term, setTerm] = useState('')
  const [page, setPage] = useState(1)
  const q = useQuery({ queryKey: ['adm-audit', term, page], queryFn: () => adminApi.audit({ action: term, page }), retry: false })
  const csv = useMutation({ mutationFn: () => superApi.exportAudit(term) })
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1
  return (
    <>
      <div className="adm-head"><h1>{t('Журнал действий')}</h1><Button aria-busy={csv.isPending} disabled={csv.isPending} onClick={() => csv.mutate()}>{t('Скачать CSV')}</Button></div>
      {csv.isError && <p role="alert" className="form-error">{messageOf(csv.error)}</p>}
      <form className="adm-filters" onSubmit={(e) => { e.preventDefault(); setTerm(action.trim()); setPage(1) }}>
        <input aria-label={t('Действие')} placeholder={t('Например: order.refund')} value={action} onChange={(e) => setAction(e.target.value)} />
        <Button type="submit" variant="secondary">{t('Найти')}</Button>
      </form>
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.items.length === 0 ? <Empty icon="log">{t('Записей нет.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Время')}</th><th>{t('Сотрудник')}</th><th>{t('Действие')}</th><th>{t('Объект')}</th><th>IP</th></tr></thead>
            <tbody>
              {q.data.items.map((e) => (
                <tr key={e.id}><td>{dateTime(e.createdAt)}</td><td>{e.userName ?? '—'}</td><td>{e.action}</td><td>{e.entity}{e.entityId ? ` · ${e.entityId.slice(0, 8)}` : ''}</td><td>{e.ip ?? ''}</td></tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      {pages > 1 && (
        <div className="acc-pager">
          <Button variant="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>{t('Назад')}</Button>
          <span>{page} / {pages}</span>
          <Button variant="secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>{t('Далее')}</Button>
        </div>
      )}
    </>
  )
}
