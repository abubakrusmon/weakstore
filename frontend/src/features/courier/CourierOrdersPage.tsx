import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { money, plural } from '@/shared/lib/format'
import { courierApi, distanceLabel, dueState, hhmm, stageLabel, type CourierOrder, type Tab } from './courierApi'
import { LoadError, Loading } from './CourierUi'
import { useI18n } from '@/shared/i18n/I18n'
import { Empty } from '@/shared/ui/Empty'

const tabs: { id: Tab; label: string }[] = [
  { id: 'new', label: 'Новые' },
  { id: 'active', label: 'Активные' },
  { id: 'done', label: 'Сегодня' },
]

export function OrderCard({ o }: { o: CourierOrder }) {
  const { t } = useI18n()
  const due = dueState(o.status === 'AssignedToCourier' || o.status === 'PickedUp' || o.status === 'OnTheWay' ? o.dueAt : null, Date.now(), t)
  return (
    <Link to={`/courier/orders/${o.id}`} className="cr-card">
      <div className="cr-card-top">
        <strong>№ {o.number}</strong>
        <span className={'cr-pill st-' + o.status}>{t(stageLabel(o))}</span>
      </div>
      <p className="cr-addr">{o.addressText ?? t('Адрес не указан')}</p>
      <div className="cr-meta">
        {o.slotFrom && <span>{hhmm(o.slotFrom)}–{hhmm(o.slotTo)}</span>}
        {o.distanceMeters != null && <span>{distanceLabel(o.distanceMeters, t)}</span>}
        <span>{t(plural(o.itemsCount, t('место'), t('места'), t('мест')).replace(String(o.itemsCount), '{n}'), { n: o.itemsCount })}</span>
      </div>
      <div className="cr-card-foot">
        {due && <span className={'cr-due ' + due.tone}>{due.text}</span>}
        {o.amountToCollect > 0 && !o.collectedMethod
          ? <span className="cr-collect">{t('Получить {sum}', { sum: money(o.amountToCollect) })}</span>
          : <span className="cr-paid">{o.paymentMethod === 'Online' ? t('Оплачен онлайн') : t('Оплата получена')}</span>}
      </div>
    </Link>
  )
}

export function CourierOrdersPage() {
  const { t } = useI18n()
  const [tab, setTab] = useState<Tab>('active')
  const shift = useQuery({ queryKey: ['courier', 'shift'], queryFn: courierApi.shift })
  const list = useQuery({ queryKey: ['courier', 'orders', tab], queryFn: () => courierApi.orders(tab), refetchInterval: 20_000, networkMode: 'always' })
  const off = shift.data?.status === 'OffShift'

  return (
    <>
      <h1 className="cr-h">{t('Заказы')}</h1>
      {off && (
        <div className="cr-note" role="status">
          {t('Вы не на смене.')} <Link to="/courier/shift">{t('Начать смену')}</Link>, {t('чтобы получать заказы.')}
        </div>
      )}
      <div className="cr-tabs" role="tablist" aria-label={t('Список заказов')}>
        {tabs.map((x) => (
          <button key={x.id} type="button" role="tab" aria-selected={tab === x.id} className={'cr-seg' + (tab === x.id ? ' on' : '')} onClick={() => setTab(x.id)}>{t(x.label)}</button>
        ))}
      </div>
      {list.isLoading && <Loading />}
      {list.isError && <LoadError error={list.error} onRetry={() => void list.refetch()} />}
      {list.data && list.data.length === 0 && <Empty icon="orders">{t(tab === 'new' ? 'Новых заказов нет.' : tab === 'active' ? 'Активных заказов нет.' : 'Сегодня заказов ещё не было.')}</Empty>}
      <div className="cr-list" key={tab}>{list.data?.map((o) => <OrderCard key={o.id} o={o} />)}</div>
    </>
  )
}
