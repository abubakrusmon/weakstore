import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { money, plural } from '@/shared/lib/format'
import { messageOf } from '@/features/auth/errors'
import { courierApi, distanceLabel, dueState, hhmm, stageLabel, type CourierOrder, type Tab } from './courierApi'

const tabs: { id: Tab; label: string }[] = [
  { id: 'new', label: 'Новые' },
  { id: 'active', label: 'Активные' },
  { id: 'done', label: 'Сегодня' },
]

export function OrderCard({ o }: { o: CourierOrder }) {
  const due = dueState(o.status === 'AssignedToCourier' || o.status === 'PickedUp' || o.status === 'OnTheWay' ? o.dueAt : null)
  return (
    <Link to={`/courier/orders/${o.id}`} className="cr-card">
      <div className="cr-card-top">
        <strong>№ {o.number}</strong>
        <span className={'cr-pill st-' + o.status}>{stageLabel(o)}</span>
      </div>
      <p className="cr-addr">{o.addressText ?? 'Адрес не указан'}</p>
      <div className="cr-meta">
        {o.slotFrom && <span>{hhmm(o.slotFrom)}–{hhmm(o.slotTo)}</span>}
        {o.distanceMeters != null && <span>{distanceLabel(o.distanceMeters)}</span>}
        <span>{plural(o.itemsCount, 'место', 'места', 'мест')}</span>
      </div>
      <div className="cr-card-foot">
        {due && <span className={'cr-due ' + due.tone}>{due.text}</span>}
        {o.amountToCollect > 0 && !o.collectedMethod
          ? <span className="cr-collect">Получить {money(o.amountToCollect)}</span>
          : <span className="cr-paid">{o.paymentMethod === 'Online' ? 'Оплачен онлайн' : 'Оплата получена'}</span>}
      </div>
    </Link>
  )
}

export function CourierOrdersPage() {
  const [tab, setTab] = useState<Tab>('active')
  const shift = useQuery({ queryKey: ['courier', 'shift'], queryFn: courierApi.shift })
  const list = useQuery({ queryKey: ['courier', 'orders', tab], queryFn: () => courierApi.orders(tab), refetchInterval: 20_000 })
  const off = shift.data?.status === 'OffShift'

  return (
    <>
      <h1 className="cr-h">Заказы</h1>
      {off && (
        <div className="cr-note" role="status">
          Вы не на смене. <Link to="/courier/shift">Начать смену</Link>, чтобы получать заказы.
        </div>
      )}
      <div className="cr-tabs" role="tablist" aria-label="Список заказов">
        {tabs.map((t) => (
          <button key={t.id} type="button" role="tab" aria-selected={tab === t.id} className={'cr-seg' + (tab === t.id ? ' on' : '')} onClick={() => setTab(t.id)}>{t.label}</button>
        ))}
      </div>
      {list.isLoading && <p className="cr-muted" role="status">Загрузка…</p>}
      {list.isError && <p className="cr-err" role="alert">{messageOf(list.error)}</p>}
      {list.data && list.data.length === 0 && <p className="cr-empty">{tab === 'new' ? 'Новых заказов нет.' : tab === 'active' ? 'Активных заказов нет.' : 'Сегодня заказов ещё не было.'}</p>}
      <div className="cr-list">{list.data?.map((o) => <OrderCard key={o.id} o={o} />)}</div>
    </>
  )
}
