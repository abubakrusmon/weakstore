import { Select } from '@/shared/ui/Select'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { payStatusLabel, statusLabel } from '@/features/cart/cartApi'
import { Button } from '@/shared/ui/Button'
import { dateTime, money } from '@/shared/lib/format'
import { adminApi, ORDER_STATUSES, tone } from './adminApi'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'

export function AdminOrdersPage() {
  const { t } = useI18n()
  const { can } = useAuth()
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [page, setPage] = useState(1)
  const q = useQuery({ queryKey: ['adm-orders', status, term, page], queryFn: () => adminApi.orders({ status, search: term, page }), retry: false })
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1

  return (
    <>
      <h1>{t('Заказы')}</h1>
      {can('orders.edit') && <p><Link to="/admin/orders/new" className="acc-link">{t('+ Заказ по телефону')}</Link></p>}
      <form className="adm-filters" onSubmit={(e) => { e.preventDefault(); setTerm(search.trim()); setPage(1) }}>
        <Select aria-label={t('Статус')} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1) }}>
          <option value="">{t('Все статусы')}</option>
          {ORDER_STATUSES.map((s) => <option key={s} value={s}>{t(statusLabel(s))}</option>)}
        </Select>
        <input aria-label={t('Поиск по заказам')} placeholder={t('Номер, имя или телефон')} value={search} onChange={(e) => setSearch(e.target.value)} />
        <Button type="submit" variant="secondary">{t('Найти')}</Button>
      </form>
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.items.length === 0 ? <Empty icon="orders">{t('Заказов не найдено.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>№</th><th>{t('Дата')}</th><th>{t('Клиент')}</th><th>{t('Сумма')}</th><th>{t('Статус')}</th><th>{t('Оплата')}</th></tr></thead>
            <tbody>
              {q.data.items.map((o) => (
                <tr key={o.id}>
                  <td><Link to={`/admin/orders/${o.id}`} className="acc-link">№{o.number}</Link></td>
                  <td>{o.createdAt ? dateTime(o.createdAt) : ''}</td>
                  <td>{o.contactName}<div className="adm-muted">{o.contactPhone}</div></td>
                  <td>{money(o.total)}</td>
                  <td><span className={'pill ' + tone(o.status)}>{t(statusLabel(o.status))}</span></td>
                  <td>{t(payStatusLabel(o.paymentStatus))}</td>
                </tr>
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
