import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { statusLabel } from '@/features/cart/cartApi'
import { Link } from 'react-router-dom'
import { dateTime, money } from '@/shared/lib/format'
import { adminApi } from './adminApi'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'

export function CustomersPage() {
  const { t } = useI18n()
  const { can } = useAuth()
  const qc = useQueryClient()
  const [search, setSearch] = useState('')
  const [blocked, setBlocked] = useState(false)
  const [page, setPage] = useState(1)
  const [openId, setOpenId] = useState<string | null>(null)
  const [err, setErr] = useState('')
  const q = useQuery({ queryKey: ['adm-customers', search, blocked, page], queryFn: () => adminApi.customers({ search: search.trim() || undefined, blocked: blocked || undefined, page }), retry: false })
  const card = useQuery({ queryKey: ['adm-customer', openId], queryFn: () => adminApi.customer(openId!), enabled: !!openId, retry: false })
  const block = useMutation({
    mutationFn: (v: { id: string; block: boolean }) => adminApi.blockCustomer(v.id, v.block),
    onSuccess: () => { setErr(''); void qc.invalidateQueries({ queryKey: ['adm-customers'] }); void qc.invalidateQueries({ queryKey: ['adm-customer'] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1

  return (
    <>
      <div className="adm-head"><h1>{t('Покупатели')}</h1></div>
      <div className="adm-filters">
        <input type="text" aria-label={t('Поиск покупателя')} placeholder={t('Имя, телефон или e-mail')} value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />
        <label className="co-choice"><input type="checkbox" checked={blocked} onChange={(e) => { setBlocked(e.target.checked); setPage(1) }} />{' '}{t('Только заблокированные')}</label>
      </div>
      {err && <p role="alert" className="form-error">{err}</p>}
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.items.length === 0 ? <Empty icon="users">{t('Покупатели не найдены.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Имя')}</th><th>{t('Телефон')}</th><th>{t('Заказов')}</th><th>{t('Потрачено')}</th><th>{t('Последний вход')}</th><th></th></tr></thead>
            <tbody>
              {q.data.items.map((c) => (
                <tr key={c.id}>
                  <td>{c.name}{c.isBlocked && <> <span className="pill bad">{t('Заблокирован')}</span></>}<div className="adm-muted">{c.email ?? ''}</div></td>
                  <td>{c.phone ?? '—'}</td><td>{c.ordersCount}</td><td>{money(c.totalSpent)}</td>
                  <td>{c.lastLoginAt ? dateTime(c.lastLoginAt) : '—'}</td>
                  <td className="adm-inline">
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Карточка')}: ${c.name}`} onClick={() => setOpenId(openId === c.id ? null : c.id)}>{openId === c.id ? t('Скрыть') : t('Карточка')}</button>
                    {can('customers.block') && <button type="button" className="adm-linkbtn" onClick={() => block.mutate({ id: c.id, block: !c.isBlocked })}>{c.isBlocked ? t('Разблокировать') : t('Заблокировать')}</button>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      {pages > 1 && (
        <div className="adm-inline">
          <button type="button" className="adm-linkbtn" disabled={page <= 1} onClick={() => setPage(page - 1)}>{t('← Назад')}</button>
          <span className="adm-muted">{t('Страница {page} из {pages}', { page, pages })}</span>
          <button type="button" className="adm-linkbtn" disabled={page >= pages} onClick={() => setPage(page + 1)}>{t('Вперёд →')}</button>
        </div>
      )}
      {openId && (
        <section className="adm-panel" aria-label={t('Карточка покупателя')}>
          {card.isPending && <Skeleton variant="form" />}
          {card.isError && <p role="alert" className="form-error">{messageOf(card.error)}</p>}
          {card.data && (
            <>
              <h2>{card.data.customer.name}</h2>
              {card.data.masked && <p className="adm-muted">{t('Контакты скрыты: нет права на просмотр персональных данных.')}</p>}
              <h2>{t('Адреса')}</h2>
              {card.data.addresses.length === 0 ? <Empty icon="home">{t('Адресов нет.')}</Empty> : (
                <ul className="adm-rows">{card.data.addresses.map((a) => <li key={a.id}><span>{a.text}</span>{a.isDefault && <span className="pill info">{t('Основной')}</span>}</li>)}</ul>
              )}
              <h2>{t('Заказы')}</h2>
              {card.data.orders.length === 0 ? <Empty icon="orders">{t('Заказов нет.')}</Empty> : (
                <ul className="adm-rows">
                  {card.data.orders.map((o) => (
                    <li key={o.id}>
                      {can('orders.view') ? <Link to={`/admin/orders/${o.id}`} className="acc-link">№{o.number}</Link> : <span>№{o.number}</span>}
                      <span>{t(statusLabel(o.status))} · {dateTime(o.createdAt)}</span><strong>{money(o.total)}</strong>
                    </li>
                  ))}
                </ul>
              )}
            </>
          )}
        </section>
      )}
    </>
  )
}
