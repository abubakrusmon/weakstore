import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { statusLabel } from '@/features/cart/cartApi'
import { money } from '@/shared/lib/format'
import { adminApi } from './adminApi'
import { Icon } from './icons'

function Stat({ tone, icon, label, value }: { tone: string; icon: string; label: string; value: string | number }) {
  return (
    <div className="adm-stat">
      <span className={`adm-ic ${tone}`}><Icon name={icon} /></span>
      <span className="adm-stat-l">{label}</span>
      <strong>{value}</strong>
    </div>
  )
}

const dayKey = (d: Date) => d.toISOString().slice(0, 10)

export function DashboardPage() {
  const { can, user } = useAuth()
  const orders = useQuery({ queryKey: ['adm-dash-orders'], queryFn: () => adminApi.orders({ pageSize: 100 }), enabled: can('orders.view'), retry: false })
  const couriers = useQuery({ queryKey: ['adm-couriers'], queryFn: adminApi.couriers, enabled: can('couriers.view'), retry: false })
  const low = useQuery({ queryKey: ['adm-low'], queryFn: () => adminApi.stock({ onlyLow: true, pageSize: 1 }), enabled: can('stock.view'), retry: false })
  const products = useQuery({ queryKey: ['adm-products-count'], queryFn: () => adminApi.products({}), enabled: can('products.view'), retry: false })

  const list = orders.data?.items ?? []
  const live = list.filter((o) => o.status !== 'Cancelled')
  const today = dayKey(new Date())
  const todayOrders = list.filter((o) => o.createdAt && dayKey(new Date(o.createdAt)) === today)
  const revenue = live.reduce((s, o) => s + o.total, 0)
  const avg = live.length ? revenue / live.length : 0

  const days = Array.from({ length: 7 }, (_, i) => { const d = new Date(); d.setDate(d.getDate() - (6 - i)); return d })
  const perDay = days.map((d) => {
    const k = dayKey(d)
    const of = live.filter((o) => o.createdAt && dayKey(new Date(o.createdAt)) === k)
    return { label: d.toLocaleDateString('ru-RU', { day: '2-digit', month: '2-digit' }), count: of.length, sum: of.reduce((s, o) => s + o.total, 0) }
  })
  const maxSum = Math.max(1, ...perDay.map((d) => d.sum))

  const byStatus = new Map<string, number>()
  list.forEach((o) => byStatus.set(o.status, (byStatus.get(o.status) ?? 0) + 1))

  const top = new Map<string, number>()
  live.forEach((o) => o.items.forEach((i) => top.set(i.name, (top.get(i.name) ?? 0) + i.quantity)))
  const topList = [...top.entries()].sort((a, b) => b[1] - a[1]).slice(0, 5)

  const free = couriers.data?.filter((c) => !c.isBlocked && c.status === 'Free').length ?? 0
  const onShift = couriers.data?.filter((c) => !c.isBlocked && c.status !== 'OffShift').length ?? 0

  return (
    <>
      <h1>Здравствуйте, {user?.name}</h1>
      <div className="adm-cards">
        {can('orders.view') && <>
          <Stat tone="blue" icon="orders" label="Заказов всего" value={orders.data?.total ?? '—'} />
          <Stat tone="green" icon="today" label="Сегодня" value={orders.isSuccess ? todayOrders.length : '—'} />
          <Stat tone="amber" icon="money" label={`Выручка (последние ${list.length})`} value={orders.isSuccess ? money(revenue) : '—'} />
          <Stat tone="violet" icon="receipt" label="Средний чек" value={orders.isSuccess ? money(Math.round(avg)) : '—'} />
        </>}
        {can('couriers.view') && <Stat tone="cyan" icon="courier" label="Курьеры: свободно / на смене" value={couriers.isSuccess ? `${free} / ${onShift}` : '—'} />}
        {can('stock.view') && <Stat tone="red" icon="alert" label="Заканчивается на складе" value={low.data?.total ?? '—'} />}
        {can('products.view') && <Stat tone="blue" icon="phone" label="Товаров в каталоге" value={products.data?.total ?? '—'} />}
      </div>

      {can('orders.view') && (
        <div className="adm-two">
          <section className="adm-panel" aria-label="Выручка по дням">
            <h2>Выручка за 7 дней</h2>
            <div className="adm-bars">
              {perDay.map((d) => (
                <div key={d.label} className="adm-bar" title={`${d.count} зак. · ${money(d.sum)}`}>
                  <span className="adm-bar-fill" style={{ height: `${Math.max(2, (d.sum / maxSum) * 100)}%` }} />
                  <small>{d.label}</small>
                </div>
              ))}
            </div>
          </section>
          <section className="adm-panel" aria-label="Заказы по статусам">
            <h2>Статусы заказов</h2>
            {byStatus.size === 0 ? <p className="adm-muted">Заказов пока нет.</p> : (
              <ul className="adm-rows">
                {[...byStatus.entries()].map(([s, n]) => <li key={s}><span>{statusLabel(s)}</span><strong>{n}</strong></li>)}
              </ul>
            )}
          </section>
          <section className="adm-panel" aria-label="Популярные товары">
            <h2>Популярные товары</h2>
            {topList.length === 0 ? <p className="adm-muted">Данных пока нет.</p> : (
              <ul className="adm-rows">{topList.map(([n, c]) => <li key={n}><span>{n}</span><strong>{c} шт.</strong></li>)}</ul>
            )}
          </section>
          <section className="adm-panel" aria-label="Последние заказы">
            <h2>Последние заказы</h2>
            {list.length === 0 ? <p className="adm-muted">Заказов пока нет.</p> : (
              <ul className="adm-rows">
                {list.slice(0, 5).map((o) => <li key={o.id}><Link to={`/admin/orders/${o.id}`} className="acc-link">№{o.number}</Link><span>{statusLabel(o.status)}</span><strong>{money(o.total)}</strong></li>)}
              </ul>
            )}
          </section>
        </div>
      )}
      {orders.isSuccess && orders.data.total > list.length && <p className="adm-muted">Статистика посчитана по последним {list.length} заказам из {orders.data.total}.</p>}
    </>
  )
}
