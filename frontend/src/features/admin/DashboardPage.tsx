import { useEffect, useRef, useState, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { statusLabel } from '@/features/cart/cartApi'
import { money } from '@/shared/lib/format'
import { adminApi } from './adminApi'
import { Icon } from './icons'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'
import { useCountUp } from '@/shared/lib/motion'

const whole = (n: number) => String(n)

/** Число, набегающее от нуля. Пока идёт набег, показываем целые; в конце — точное значение. */
function CountUp({ value, animate, format = whole }: { value: number; animate: boolean; format?: (n: number) => string }) {
  const part = useCountUp(animate)
  return <>{format(part === 1 ? value : Math.round(value * part))}</>
}

function Stat({ tone, icon, label, value }: { tone: string; icon: string; label: string; value: ReactNode }) {
  return (
    <div className="adm-stat">
      <span className={`adm-ic ${tone}`}><Icon name={icon} /></span>
      <span className="adm-stat-l">{label}</span>
      <strong>{value}</strong>
    </div>
  )
}

const reasonLabel = (r: string) => ({ not_delivered: 'Не доставлен', overdue: 'Просрочен', not_accepted: 'Не принят курьером', unpaid: 'Не оплачен' })[r] ?? r
const iso = (d: Date) => d.toISOString()

export function DashboardPage() {
  const { t } = useI18n()
  const { can, user } = useAuth()
  const [days, setDays] = useState(7)
  const to = new Date(); to.setHours(23, 59, 59, 0)
  const from = new Date(); from.setDate(from.getDate() - (days - 1)); from.setHours(0, 0, 0, 0)
  const q = useQuery({
    queryKey: ['adm-dashboard', days, from.toDateString()],
    queryFn: () => adminApi.dashboard(iso(from), iso(to)),
    enabled: can('orders.view'), retry: false, refetchInterval: 60_000,
  })
  const d = q.data
  const counted = useRef(false)
  useEffect(() => { if (d) counted.current = true }, [d])
  const num = (value: number, format?: (n: number) => string) => <CountUp value={value} animate={!counted.current} format={format} />
  const statuses: [string, number][] = !d ? [] : Array.isArray(d.byStatus) ? d.byStatus.map((s) => [s.status, s.count]) : Object.entries(d.byStatus ?? {})
  const maxRev = Math.max(1, ...(d?.days ?? []).map((x) => x.revenue ?? x.orders))
  const hasRev = d?.revenue != null

  return (
    <>
      <div className="adm-head">
        <h1>{t('Здравствуйте, {name}', { name: user?.name ?? '' })}</h1>
        {can('orders.view') && (
          <div className="adm-seg" role="group" aria-label={t('Период')}>
            {[7, 30].map((n) => <button key={n} type="button" aria-pressed={days === n} className={days === n ? 'on' : ''} onClick={() => setDays(n)}>{t('{n} дней', { n })}</button>)}
          </div>
        )}
      </div>
      {user?.type === 'Admin' && !can('orders.view') && (
        <div className="adm-notice" role="status">{t('Ваш доступ пока ограничен: разделы появятся, когда супер-админ выдаст вам права (роли).')}</div>
      )}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.isPending && can('orders.view') && <Skeleton variant="cards" />}
      {d && (
        <>
          <div className="adm-cards">
            <Stat tone="blue" icon="orders" label={t('Заказов за период')} value={num(d.orders)} />
            <Stat tone="green" icon="today" label={t('Доставлено')} value={num(d.delivered)} />
            <Stat tone="red" icon="alert" label={t('Отменено / не доставлено')} value={<>{num(d.cancelled)} / {num(d.notDelivered)}</>} />
            {hasRev && <Stat tone="amber" icon="money" label={t('Выручка')} value={num(d.revenue ?? 0, money)} />}
            {d.averageCheck != null && <Stat tone="violet" icon="receipt" label={t('Средний чек')} value={num(Math.round(d.averageCheck), money)} />}
            {d.onTimeShare != null && <Stat tone="cyan" icon="courier" label={t('Доставлено в срок')} value={num(Math.round(d.onTimeShare * 100), (n) => `${n}%`)} />}
            {d.couriersOnShift != null && <Stat tone="cyan" icon="courier" label={t('Курьеров на смене')} value={num(d.couriersOnShift.length)} />}
            {d.lowStock != null && <Stat tone="red" icon="box" label={t('Заканчивается на складе')} value={num(d.lowStock.length)} />}
            {d.pendingReviews != null && <Stat tone="violet" icon="log" label={t('Отзывов на модерации')} value={num(d.pendingReviews)} />}
          </div>

          <div className="adm-two">
            <section className="adm-panel" aria-label={t('Динамика по дням')}>
              <h2>{hasRev ? t('Выручка по дням') : t('Заказы по дням')}</h2>
              <div className="adm-bars">
                {d.days.map((x) => {
                  const v = x.revenue ?? x.orders
                  return (
                    <div key={x.date} className="adm-bar" title={t('{n} зак.', { n: x.orders }) + (x.revenue != null ? ` · ${money(x.revenue)}` : '')}>
                      <span className="adm-bar-fill" style={{ height: `${Math.max(2, (v / maxRev) * 100)}%` }} />
                      <small>{x.date.slice(8, 10)}.{x.date.slice(5, 7)}</small>
                    </div>
                  )
                })}
              </div>
            </section>
            <section className="adm-panel" aria-label={t('Заказы по статусам')}>
              <h2>{t('Статусы заказов')}</h2>
              {statuses.length === 0 ? <Empty icon="orders">{t('Заказов пока нет.')}</Empty> : (
                <ul className="adm-rows">{statuses.map(([s, n]) => <li key={s}><span>{t(statusLabel(s))}</span><strong>{n}</strong></li>)}</ul>
              )}
            </section>
            <section className="adm-panel" aria-label={t('Популярные товары')}>
              <h2>{t('Популярные товары')}</h2>
              {d.topProducts.length === 0 ? <Empty icon="chart">{t('Данных пока нет.')}</Empty> : (
                <ul className="adm-rows">{d.topProducts.slice(0, 6).map((p) => <li key={p.productId}><span>{p.name}</span><strong>{t('{n} шт.', { n: p.quantity })}</strong></li>)}</ul>
              )}
            </section>
            <section className="adm-panel" aria-label={t('Проблемные заказы')}>
              <h2>{t('Требуют внимания')}</h2>
              {d.problemOrders.length === 0 ? <Empty icon="alert">{t('Проблемных заказов нет.')}</Empty> : (
                <ul className="adm-rows">
                  {d.problemOrders.slice(0, 8).map((o) => (
                    <li key={o.id}><Link to={`/admin/orders/${o.id}`} className="acc-link">№{o.number}</Link><span className="pill warn">{t(reasonLabel(o.reason))}</span></li>
                  ))}
                </ul>
              )}
            </section>
          </div>
        </>
      )}
    </>
  )
}
