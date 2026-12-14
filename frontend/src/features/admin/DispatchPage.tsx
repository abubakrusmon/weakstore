import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { statusLabel } from '@/features/cart/cartApi'
import { Select } from '@/shared/ui/Select'
import { dateTime, money } from '@/shared/lib/format'
import { adminApi, courierStatusLabel, transportLabel, type DispatchOrder, type LiveCourier } from './adminApi'
import { useI18n, type Translate } from '@/shared/i18n/I18n'
import { AutoAssignPanel } from './AutoAssignPanel'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'
import { LiveMap, type MapPoint } from '@/shared/ui/LiveMap'

const ago = (iso: string | null, t: Translate) => {
  if (!iso) return t('нет данных')
  const m = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60000))
  return m < 1 ? t('только что') : m < 60 ? t('{m} мин назад', { m }) : t('{h} ч назад', { h: Math.floor(m / 60) })
}
const tone = (s: LiveCourier['status']) => (s === 'Free' ? 'ok' : s === 'Busy' ? 'warn' : s === 'Break' ? 'info' : 'bad')
const mapUrl = (lat: number, lng: number) => `https://www.openstreetmap.org/?mlat=${lat}&mlon=${lng}#map=16/${lat}/${lng}`

function OrderRow({ o, couriers, fromCourier }: { o: DispatchOrder; couriers: LiveCourier[]; fromCourier: string | null }) {
  const { t } = useI18n()
  const { can } = useAuth()
  const qc = useQueryClient()
  const [target, setTarget] = useState('')
  const [err, setErr] = useState('')
  const run = useMutation({
    mutationFn: () => (fromCourier ? adminApi.reassign(o.id, target, 'Переназначено диспетчером') : adminApi.assignOrder(o.id, target)),
    onSuccess: () => { setErr(''); setTarget(''); void qc.invalidateQueries({ queryKey: ['adm-live'] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  const options = couriers.filter((c) => c.id !== fromCourier && c.status !== 'OffShift')
  const late = o.dueAt && new Date(o.dueAt).getTime() < Date.now()
  return (
    <li className="adm-dsp-order">
      <div>
        <Link to={`/admin/orders/${o.id}`} className="acc-link">№{o.number}</Link> · {t(statusLabel(o.status))} · {money(o.total)}
        <div className="adm-muted">{o.addressText ?? t('Адрес не указан')}{o.dueAt && <> · {t('к')} {dateTime(o.dueAt)}{late ? ` ${t('(просрочен)')}` : ''}</>}</div>
      </div>
      {can('orders.assign_courier') && (
        <div className="adm-inline">
          <Select aria-label={t('Курьер для заказа {n}', { n: o.number })} value={target} onChange={(e) => setTarget(e.target.value)}>
            <option value="">{fromCourier ? t('Переназначить…') : t('Назначить…')}</option>
            {options.map((c) => <option key={c.id} value={c.id}>{c.name} · {t(courierStatusLabel(c.status))}</option>)}
          </Select>
          <button type="button" className="adm-linkbtn" disabled={!target || run.isPending} aria-label={t('Подтвердить для заказа {n}', { n: o.number })} onClick={() => run.mutate()}>{fromCourier ? t('Переназначить') : t('Назначить')}</button>
        </div>
      )}
      {err && <p role="alert" className="form-error">{err}</p>}
    </li>
  )
}

export function DispatchPage() {
  const { t } = useI18n()
  const q = useQuery({ queryKey: ['adm-live'], queryFn: adminApi.live, refetchInterval: 15_000, retry: false })
  const d = q.data
  // Курьеры синим, адреса заказов (у которых известны координаты) — оранжевым.
  const points: MapPoint[] = !d ? [] : [
    ...d.couriers.flatMap((c) => (c.lat != null && c.lng != null ? [{ id: c.id, lat: c.lat, lng: c.lng, label: c.name, kind: 'courier' as const }] : [])),
    ...[...d.unassigned, ...d.couriers.flatMap((c) => c.orders)].flatMap((o) =>
      (o.lat != null && o.lng != null ? [{ id: o.id, lat: o.lat, lng: o.lng, label: `№${o.number} ${o.addressText ?? ''}`, kind: 'order' as const }] : [])),
  ]
  return (
    <>
      <div className="adm-head"><h1>{t('Диспетчерская')}</h1><span className="adm-muted">{t('Обновляется каждые 15 секунд')}</span></div>
      <AutoAssignPanel />
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {d && (
        <>
          <LiveMap label={t('Курьеры и заказы на карте')} points={points} />
          <section className="adm-panel" aria-label={t('Заказы без курьера')}>
            <h2>{t('Без курьера ({n})', { n: d.unassigned.length })}</h2>
            {d.unassigned.length === 0 ? <p className="adm-muted">{t('Все заказы распределены.')}</p> : (
              <ul className="adm-rows">{d.unassigned.map((o) => <OrderRow key={o.id} o={o} couriers={d.couriers} fromCourier={null} />)}</ul>
            )}
          </section>
          {d.couriers.length === 0 && <Empty icon="courier">{t('Курьеров на смене нет.')}</Empty>}
          <div className="adm-two">
            {d.couriers.map((c) => (
              <section key={c.id} className="adm-panel" aria-label={t('Курьер {name}', { name: c.name })}>
                <div className="adm-head">
                  <div><strong>{c.name}</strong><div className="adm-muted">{t(transportLabel(c.transport))}{c.phone ? ` · ${c.phone}` : ''}</div></div>
                  <span className={`pill ${tone(c.status)}`}>{t(courierStatusLabel(c.status))}</span>
                </div>
                <div className="adm-muted">
                  {c.lat != null && c.lng != null
                    ? <>{t('Позиция:')}{' '}<a className="acc-link" href={mapUrl(c.lat, c.lng)} target="_blank" rel="noreferrer">{t('на карте')}</a>, {ago(c.locationUpdatedAt, t)}</>
                    : t('Геопозиция не передаётся')}
                  {c.locationSuspicious && <> <span className="pill warn">{t('Подозрительная геопозиция')}</span></>}
                </div>
                {c.orders.length === 0 ? <Empty icon="orders">{t('Активных заказов нет.')}</Empty> : (
                  <ul className="adm-rows">{c.orders.map((o) => <OrderRow key={o.id} o={o} couriers={d.couriers} fromCourier={c.id} />)}</ul>
                )}
              </section>
            ))}
          </div>
        </>
      )}
    </>
  )
}
