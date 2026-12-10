import { Select } from '@/shared/ui/Select'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { payStatusLabel, statusLabel } from '@/features/cart/cartApi'
import { Button } from '@/shared/ui/Button'
import { dateTime, money } from '@/shared/lib/format'
import { adminApi, ORDER_STATUSES, tone } from './adminApi'

export function AdminOrdersPage() {
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [page, setPage] = useState(1)
  const q = useQuery({ queryKey: ['adm-orders', status, term, page], queryFn: () => adminApi.orders({ status, search: term, page }), retry: false })
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1

  return (
    <>
      <h1>Заказы</h1>
      <form className="adm-filters" onSubmit={(e) => { e.preventDefault(); setTerm(search.trim()); setPage(1) }}>
        <Select aria-label="Статус" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1) }}>
          <option value="">Все статусы</option>
          {ORDER_STATUSES.map((s) => <option key={s} value={s}>{statusLabel(s)}</option>)}
        </Select>
        <input aria-label="Поиск по заказам" placeholder="Номер, имя или телефон" value={search} onChange={(e) => setSearch(e.target.value)} />
        <Button type="submit" variant="secondary">Найти</Button>
      </form>
      {q.isPending && <p aria-busy="true">Загрузка…</p>}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.items.length === 0 ? <p className="adm-muted">Заказов не найдено.</p> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>№</th><th>Дата</th><th>Клиент</th><th>Сумма</th><th>Статус</th><th>Оплата</th></tr></thead>
            <tbody>
              {q.data.items.map((o) => (
                <tr key={o.id}>
                  <td><Link to={`/admin/orders/${o.id}`} className="acc-link">№{o.number}</Link></td>
                  <td>{o.createdAt ? dateTime(o.createdAt) : ''}</td>
                  <td>{o.contactName}<div className="adm-muted">{o.contactPhone}</div></td>
                  <td>{money(o.total)}</td>
                  <td><span className={'pill ' + tone(o.status)}>{statusLabel(o.status)}</span></td>
                  <td>{payStatusLabel(o.paymentStatus)}</td>
                </tr>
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
