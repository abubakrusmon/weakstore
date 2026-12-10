import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { dateTime } from '@/shared/lib/format'
import { adminApi } from './adminApi'

export function AuditPage() {
  const [action, setAction] = useState('')
  const [term, setTerm] = useState('')
  const [page, setPage] = useState(1)
  const q = useQuery({ queryKey: ['adm-audit', term, page], queryFn: () => adminApi.audit({ action: term, page }), retry: false })
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1
  return (
    <>
      <h1>Журнал действий</h1>
      <form className="adm-filters" onSubmit={(e) => { e.preventDefault(); setTerm(action.trim()); setPage(1) }}>
        <input aria-label="Действие" placeholder="Например: order.refund" value={action} onChange={(e) => setAction(e.target.value)} />
        <Button type="submit" variant="secondary">Найти</Button>
      </form>
      {q.isPending && <p aria-busy="true">Загрузка…</p>}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.items.length === 0 ? <p className="adm-muted">Записей нет.</p> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>Время</th><th>Сотрудник</th><th>Действие</th><th>Объект</th><th>IP</th></tr></thead>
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
          <Button variant="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>Назад</Button>
          <span>{page} / {pages}</span>
          <Button variant="secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>Далее</Button>
        </div>
      )}
    </>
  )
}
