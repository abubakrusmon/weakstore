import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { cartApi, statusLabel } from '@/features/cart/cartApi'
import { Button } from '@/shared/ui/Button'
import { dateTime, money } from '@/shared/lib/format'
import { Skeleton } from '@/shared/ui/Skeleton'
import { useI18n } from '@/shared/i18n/I18n'

export function OrdersPage() {
  const { t } = useI18n()
  const [page, setPage] = useState(1)
  const q = useQuery({ queryKey: ['orders', page], queryFn: () => cartApi.orders(page, 10), retry: false })

  if (q.isPending) return <Skeleton variant="list" />
  if (q.isError) return <p role="alert" className="form-error">{messageOf(q.error)}</p>
  const { items, total, pageSize } = q.data
  if (items.length === 0) {
    return (
      <div className="acc-empty">
        <h2>{t('Заказов пока нет')}</h2>
        <p>{t('Выберите смартфон или аксессуары в каталоге.')}</p>
        <Link to="/catalog" className="btn btn-primary">{t('В каталог')}</Link>
      </div>
    )
  }
  const pages = Math.max(1, Math.ceil(total / pageSize))
  return (
    <>
      <ul className="acc-list" aria-label={t('Мои заказы')}>
        {items.map((o) => (
          <li key={o.id} className="acc-card">
            <div>
              <Link to={`/account/orders/${o.id}`} className="acc-link">{t('Заказ №{n}', { n: o.number })}</Link>
              <div className="acc-sub">{o.createdAt ? dateTime(o.createdAt) : ''} · {t('{n} поз.', { n: o.items.length })}</div>
            </div>
            <span className="acc-badge">{t(statusLabel(o.status))}</span>
            <strong>{money(o.total)}</strong>
          </li>
        ))}
      </ul>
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
