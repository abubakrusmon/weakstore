import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useParams } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { dushanbeDate, hhmm } from '@/features/courier/courierApi'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { money } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { adminApi } from './adminApi'
import { courierAdminApi, type Shift, type ShiftInput } from './courierAdminApi'
import { useCrud } from './useCrud'
import { Choice, FormActions, FormError, QueryState } from './ui'
import { Empty } from '@/shared/ui/Empty'

function Cash({ courierId, debt }: { courierId: string; debt: number }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [amount, setAmount] = useState('')
  const [err, setErr] = useState('')
  const take = useMutation({
    mutationFn: (v: number) => courierAdminApi.handover(courierId, v),
    onSuccess: () => { setAmount(''); setErr(''); void qc.invalidateQueries({ queryKey: ['adm-courier-stats', courierId] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  const submit = (e: FormEvent) => {
    e.preventDefault()
    const v = Number(amount.replace(',', '.'))
    if (!(v > 0)) return setErr(t('Сумма должна быть больше нуля.'))
    if (v > debt) return setErr(t('К сдаче только {sum}.', { sum: money(debt) }))
    if (window.confirm(t('Принять {sum} наличными?', { sum: money(v) }))) take.mutate(v)
  }
  return (
    <form className="adm-inline adm-tariffs" onSubmit={submit} noValidate aria-label={t('Приём наличных')}>
      <Input label={t('Принять наличные, сом.')} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
      <Button type="submit" aria-busy={take.isPending} disabled={take.isPending || debt <= 0}>{t('Принять')}</Button>
      {take.data && <span role="status" className="adm-muted">{t('Принято {sum}.', { sum: money(take.data.accepted) })}</span>}
      <FormError text={err} />
    </form>
  )
}

function Stats({ id }: { id: string }) {
  const { t } = useI18n()
  const { can } = useAuth()
  const [days, setDays] = useState(30)
  const from = dushanbeDate(1 - days), to = dushanbeDate()
  const q = useQuery({ queryKey: ['adm-courier-stats', id, days], queryFn: () => courierAdminApi.stats(id, from, to), retry: false })
  const s = q.data
  return (
    <section className="adm-panel" aria-label={t('Статистика')}>
      <div className="adm-head">
        <h2>{t('Статистика')}</h2>
        <div className="adm-seg" role="group" aria-label={t('Период')}>
          {[1, 7, 30, 90].map((n) => <button key={n} type="button" className={days === n ? 'on' : ''} aria-pressed={days === n} onClick={() => setDays(n)}>{n === 1 ? t('Сегодня') : t('{n} дней', { n })}</button>)}
        </div>
      </div>
      {!s ? <QueryState q={q} /> : (
        <>
          <div className="adm-cards">
            {([
              ['Доставлено', s.delivered], ['Не доставлено', s.failed], ['Заработок', money(s.earnings)],
              ['Принял наличными', money(s.cashCollected)], ['Принял картой', money(s.cardCollected)], ['Сдал наличные', money(s.cashHandedOver)],
              ['Долг по наличным', money(s.cashToHandOver)], ['Смен', s.shifts], ['Часов на смене', Math.round(s.minutesOnShift / 6) / 10],
              ['Рейтинг', s.rating ? s.rating.toFixed(1) : '—'],
            ] as const).map(([label, value]) => <div key={label} className="adm-stat"><span className="adm-stat-l">{t(label)}</span><strong>{value}</strong></div>)}
          </div>
          {can('couriers.payouts') && <Cash courierId={id} debt={s.cashToHandOver} />}
        </>
      )}
    </section>
  )
}

function ShiftForm({ item, busy, error, onSave, onCancel, onError }: {
  item: Shift | null; busy: boolean; error: string
  onSave: (v: ShiftInput) => void; onCancel: () => void; onError: (m: string) => void
}) {
  const { t } = useI18n()
  const { can } = useAuth()
  const zones = useQuery({ queryKey: ['adm-zones'], queryFn: adminApi.zones, enabled: can('delivery.zones.manage'), retry: false })
  const [date, setDate] = useState(item?.date ?? dushanbeDate())
  const [from, setFrom] = useState(hhmm(item?.from ?? '09:00'))
  const [to, setTo] = useState(hhmm(item?.to ?? '18:00'))
  const [zoneId, setZone] = useState(item?.zoneId ?? '')
  const [note, setNote] = useState(item?.note ?? '')
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!date || !from || !to) return onError(t('Укажите дату и время'))
    onSave({ date, from, to, zoneId: zoneId || null, note: note.trim() || null })
  }
  return (
    <form className="acc-form" onSubmit={submit} noValidate aria-label={t(item ? 'Правка смены' : 'Новая смена')}>
      <Input label={t('Дата')} type="date" value={date} onChange={(e) => setDate(e.target.value)} />
      <Input label={t('Начало')} type="time" value={from} onChange={(e) => setFrom(e.target.value)} />
      <Input label={t('Конец')} type="time" value={to} onChange={(e) => setTo(e.target.value)} />
      {zones.data && (
        <Choice label={t('Зона')} value={zoneId} onChange={setZone}>
          <option value="">{t('Любая')}</option>
          {zones.data.map((z) => <option key={z.id} value={z.id}>{z.name}</option>)}
        </Choice>
      )}
      <Input label={t('Заметка')} value={note} onChange={(e) => setNote(e.target.value)} />
      <FormError text={error} />
      <FormActions busy={busy} onCancel={onCancel} />
    </form>
  )
}

function ScheduleBlock({ id }: { id: string }) {
  const { t } = useI18n()
  const { can } = useAuth()
  const manage = can('couriers.manage')
  const c = useCrud<Shift, ShiftInput>({
    key: `adm-schedule-${id}`,
    list: () => courierAdminApi.schedule(id, dushanbeDate(), dushanbeDate(30)),
    save: (entryId, input) => courierAdminApi.saveShift(id, entryId, input),
    remove: (entryId) => courierAdminApi.deleteShift(id, entryId),
  })
  return (
    <section className="adm-panel" aria-label={t('Расписание')}>
      <div className="adm-head"><h2>{t('Расписание')}</h2>{manage && !c.editing && <Button variant="secondary" onClick={() => c.open('new')}>{t('Добавить смену')}</Button>}</div>
      {c.editing && <ShiftForm key={c.editing === 'new' ? 'new' : c.editing.id} item={c.editing === 'new' ? null : c.editing} busy={c.save.isPending} error={c.err}
        onSave={(v) => c.save.mutate(v)} onCancel={() => c.open(null)} onError={c.setErr} />}
      {!c.editing && <FormError text={c.err} />}
      <QueryState q={c.q} />
      {c.q.data && (c.q.data.length === 0 ? <Empty icon="today">{t('На ближайшие 30 дней смен нет.')}</Empty> : (
        <ul className="adm-rows">
          {c.q.data.map((s) => {
            const label = `${s.date} ${hhmm(s.from)}–${hhmm(s.to)}`
            return (
              <li key={s.id}>
                <span>{label}{s.zoneName ? ` · ${s.zoneName}` : ''}{s.note ? <small className="adm-muted"> — {s.note}</small> : null}</span>
                {manage && <span className="adm-inline">
                  <button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${label}`} onClick={() => c.open(s)}>{t('Изменить')}</button>
                  <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${label}`} onClick={() => c.confirmRemove(s.id, t('Удалить смену {name}?', { name: label }))}>{t('Удалить')}</button>
                </span>}
              </li>
            )
          })}
        </ul>
      ))}
    </section>
  )
}

export function CourierCardPage() {
  const { id = '' } = useParams()
  const { t } = useI18n()
  const { can } = useAuth()
  const q = useQuery({ queryKey: ['adm-couriers'], queryFn: adminApi.couriers, retry: false })
  const courier = q.data?.find((c) => c.id === id)
  return (
    <>
      <div className="adm-head">
        <h1>{courier?.name ?? t('Курьер')}</h1>
        <span className="adm-inline">
          {can('couriers.chat') && <Link to={`/admin/chat?courier=${id}`} className="btn btn-secondary">{t('Написать')}</Link>}
          <Link to="/admin/couriers" className="acc-link">{t('Все курьеры')}</Link>
        </span>
      </div>
      {courier?.phone && <p className="adm-muted">{courier.phone}</p>}
      <Stats id={id} />
      <ScheduleBlock id={id} />
    </>
  )
}
