import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { Select } from '@/shared/ui/Select'
import { money } from '@/shared/lib/format'
import { adminApi, type Slot, type Zone } from './adminApi'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'

const today = () => new Date().toISOString().slice(0, 10)
const plusDays = (n: number) => { const d = new Date(); d.setDate(d.getDate() + n); return d.toISOString().slice(0, 10) }
const hm = (t: string) => t.slice(0, 5)
const full = (t: string) => (t.length === 5 ? `${t}:00` : t)

interface Draft { name: string; price: string; freeFrom: string; min: string; polygon: string; districts: string; express: boolean; active: boolean }
const empty: Draft = { name: '', price: '0', freeFrom: '', min: '0', polygon: '', districts: '', express: false, active: true }

function ZoneForm({ zone, onDone }: { zone: Zone | null; onDone: () => void }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [d, setD] = useState<Draft>(zone ? {
    name: zone.name, price: String(zone.price), freeFrom: zone.freeFrom == null ? '' : String(zone.freeFrom), min: String(zone.minOrderAmount),
    polygon: zone.polygonGeoJson ?? '', districts: (zone.districts ?? []).join(', '), express: zone.expressEnabled, active: zone.isActive,
  } : empty)
  const [err, setErr] = useState('')
  const set = (k: keyof Draft, v: string | boolean) => setD({ ...d, [k]: v })
  const save = useMutation({
    mutationFn: () => {
      const base = { name: d.name.trim(), price: Number(d.price), freeFrom: d.freeFrom.trim() === '' ? null : Number(d.freeFrom), minOrderAmount: Number(d.min), polygonGeoJson: d.polygon.trim() || null }
      return zone
        ? adminApi.updateZone(zone.id, { ...base, districts: d.districts.split(',').map((x) => x.trim()).filter(Boolean), expressEnabled: d.express, isActive: d.active })
        : adminApi.createZone(base)
    },
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['adm-zones'] }); onDone() },
    onError: (e) => setErr(messageOf(e)),
  })
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!d.name.trim()) return setErr(t('Укажите название зоны'))
    if (![d.price, d.min].every((x) => x.trim() !== '' && Number(x) >= 0) || (d.freeFrom.trim() !== '' && Number(d.freeFrom) < 0)) return setErr(t('Суммы должны быть неотрицательными числами'))
    if (d.polygon.trim()) { try { JSON.parse(d.polygon) } catch { return setErr(t('Контур зоны — некорректный GeoJSON')) } }
    setErr(''); save.mutate()
  }
  return (
    <form className="acc-form" onSubmit={submit} noValidate aria-label={zone ? t('Изменить зону') : t('Новая зона')}>
      <Input label={t('Название')} value={d.name} onChange={(e) => set('name', e.target.value)} />
      <Input label={t('Цена доставки, сом.')} inputMode="decimal" value={d.price} onChange={(e) => set('price', e.target.value)} />
      <Input label={t('Бесплатно от суммы (необязательно)')} inputMode="decimal" value={d.freeFrom} onChange={(e) => set('freeFrom', e.target.value)} />
      <Input label={t('Минимальная сумма заказа')} inputMode="decimal" value={d.min} onChange={(e) => set('min', e.target.value)} />
      <div className="field">
        <label htmlFor="zpoly">{t('Контур зоны (GeoJSON, координаты [долгота, широта])')}</label>
        <textarea id="zpoly" rows={4} value={d.polygon} onChange={(e) => set('polygon', e.target.value)} />
        {zone && zone.polygonGeoJson === undefined && <small className="adm-muted">{t('Список не показывает текущий контур и районы. Если оставить поля пустыми, при сохранении они будут очищены.')}</small>}
      </div>
      {zone && (
        <>
          <Input label={t('Районы (через запятую)')} value={d.districts} onChange={(e) => set('districts', e.target.value)} />
          <label className="co-choice"><input type="checkbox" checked={d.express} onChange={(e) => set('express', e.target.checked)} />{' '}{t('Экспресс-доставка')}</label>
          <label className="co-choice"><input type="checkbox" checked={d.active} onChange={(e) => set('active', e.target.checked)} />{' '}{t('Зона активна')}</label>
        </>
      )}
      {err && <p role="alert" className="form-error">{err}</p>}
      <div className="acc-actions"><Button type="submit" aria-busy={save.isPending} disabled={save.isPending}>{t('Сохранить')}</Button><Button variant="secondary" onClick={onDone}>{t('Отмена')}</Button></div>
    </form>
  )
}

function Slots({ zones }: { zones: Zone[] }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [zoneId, setZoneId] = useState(zones[0]?.id ?? '')
  const [from, setFrom] = useState(today())
  const [to, setTo] = useState(plusDays(7))
  const [n, setN] = useState({ date: today(), from: '10:00', to: '12:00', cap: '5' })
  const [edit, setEdit] = useState<{ id: string; from: string; to: string; cap: string } | null>(null)
  const [err, setErr] = useState('')
  const zid = zoneId || zones[0]?.id || ''
  const q = useQuery({ queryKey: ['adm-slots', zid, from, to], queryFn: () => adminApi.slots({ zoneId: zid, from, to }), enabled: !!zid, retry: false })
  const done = () => { setErr(''); setEdit(null); void qc.invalidateQueries({ queryKey: ['adm-slots'] }) }
  const fail = (e: unknown) => setErr(messageOf(e))
  const create = useMutation({ mutationFn: () => adminApi.createSlot({ zoneId: zid, date: n.date, from: full(n.from), to: full(n.to), capacity: Number(n.cap) }), onSuccess: done, onError: fail })
  const update = useMutation({ mutationFn: (v: NonNullable<typeof edit>) => adminApi.updateSlot(v.id, { from: full(v.from), to: full(v.to), capacity: Number(v.cap) }), onSuccess: done, onError: fail })
  const remove = useMutation({ mutationFn: (id: string) => adminApi.deleteSlot(id), onSuccess: done, onError: fail })

  const add = (e: FormEvent) => {
    e.preventDefault()
    if (!n.date || !n.from || !n.to || n.to <= n.from) return setErr(t('Проверьте дату и время: конец должен быть позже начала'))
    if (!(Number(n.cap) >= 1)) return setErr(t('Вместимость — число от 1'))
    create.mutate()
  }
  const byDate = new Map<string, Slot[]>()
  q.data?.forEach((s) => byDate.set(s.date, [...(byDate.get(s.date) ?? []), s]))

  return (
    <section className="adm-panel" aria-label={t('Слоты доставки')}>
      <h2>{t('Слоты доставки')}</h2>
      <div className="adm-filters">
        <Select aria-label={t('Зона слотов')} value={zid} onChange={(e) => setZoneId(e.target.value)}>
          {zones.map((z) => <option key={z.id} value={z.id}>{z.name}</option>)}
        </Select>
        <input type="date" aria-label={t('Слоты с')} value={from} onChange={(e) => setFrom(e.target.value)} />
        <input type="date" aria-label={t('Слоты по')} value={to} onChange={(e) => setTo(e.target.value)} />
      </div>
      <form className="adm-inline" onSubmit={add} aria-label={t('Новый слот')}>
        <input type="date" aria-label={t('Дата слота')} value={n.date} onChange={(e) => setN({ ...n, date: e.target.value })} />
        <input type="time" aria-label={t('Слот с')} value={n.from} onChange={(e) => setN({ ...n, from: e.target.value })} />
        <input type="time" aria-label={t('Слот до')} value={n.to} onChange={(e) => setN({ ...n, to: e.target.value })} />
        <input type="number" min={1} aria-label={t('Вместимость слота')} value={n.cap} onChange={(e) => setN({ ...n, cap: e.target.value })} />
        <Button type="submit" aria-busy={create.isPending} disabled={create.isPending}>{t('Добавить слот')}</Button>
      </form>
      {err && <p role="alert" className="form-error">{err}</p>}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && q.data.length === 0 && <Empty icon="today">{t('На выбранные даты слотов нет.')}</Empty>}
      {[...byDate.entries()].map(([date, list]) => (
        <div key={date}>
          <h2>{new Date(date + 'T00:00:00').toLocaleDateString('ru-RU', { weekday: 'short', day: 'numeric', month: 'long' })}</h2>
          <ul className="adm-rows">
            {list.map((s) => (
              <li key={s.id}>
                {edit?.id === s.id ? (
                  <span className="adm-inline">
                    <input type="time" aria-label={t('Новое начало')} value={edit.from} onChange={(e) => setEdit({ ...edit, from: e.target.value })} />
                    <input type="time" aria-label={t('Новый конец')} value={edit.to} onChange={(e) => setEdit({ ...edit, to: e.target.value })} />
                    <input type="number" min={1} aria-label={t('Новая вместимость')} value={edit.cap} onChange={(e) => setEdit({ ...edit, cap: e.target.value })} />
                    <button type="button" className="adm-linkbtn" onClick={() => update.mutate(edit)}>{t('Сохранить')}</button>
                    <button type="button" className="adm-linkbtn" onClick={() => setEdit(null)}>{t('Отмена')}</button>
                  </span>
                ) : (
                  <>
                    <span>{hm(s.from)}–{hm(s.to)}</span>
                    <span className={s.booked >= s.capacity ? 'pill bad' : 'pill ok'}>{s.booked} / {s.capacity}</span>
                    <span className="adm-inline">
                      <button type="button" className="adm-linkbtn" onClick={() => setEdit({ id: s.id, from: hm(s.from), to: hm(s.to), cap: String(s.capacity) })}>{t('Изменить')}</button>
                      <button type="button" className="adm-linkbtn" onClick={() => { if (window.confirm(t('Удалить слот?'))) remove.mutate(s.id) }}>{t('Удалить')}</button>
                    </span>
                  </>
                )}
              </li>
            ))}
          </ul>
        </div>
      ))}
    </section>
  )
}

export function ZonesPage() {
  const { t } = useI18n()
  const { can } = useAuth()
  const qc = useQueryClient()
  const zq = useQuery({ queryKey: ['adm-zones'], queryFn: adminApi.zones, retry: false })
  const [editing, setEditing] = useState<Zone | 'new' | null>(null)
  const [err, setErr] = useState('')
  const del = useMutation({
    mutationFn: (id: string) => adminApi.deleteZone(id),
    onSuccess: () => { setErr(''); void qc.invalidateQueries({ queryKey: ['adm-zones'] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  const manage = can('delivery.zones.manage')
  const zones = zq.data ?? []

  return (
    <>
      <div className="adm-head">
        <h1>{t('Зоны и слоты доставки')}</h1>
        {manage && !editing && <Button onClick={() => setEditing('new')}>{t('Добавить зону')}</Button>}
      </div>
      {editing && <ZoneForm zone={editing === 'new' ? null : editing} onDone={() => setEditing(null)} />}
      {err && <p role="alert" className="form-error">{err}</p>}
      {zq.isPending && <Skeleton variant="table" />}
      {zq.isError && <p role="alert" className="form-error">{messageOf(zq.error)}</p>}
      {zq.data && (zones.length === 0 ? <Empty icon="route">{t('Зон пока нет.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Зона')}</th><th>{t('Доставка')}</th><th>{t('Бесплатно от')}</th><th>{t('Минимум')}</th><th>{t('Статус')}</th>{manage && <th></th>}</tr></thead>
            <tbody>
              {zones.map((z) => (
                <tr key={z.id}>
                  <td>{z.name}{z.expressEnabled && <> <span className="pill info">{t('Экспресс')}</span></>}</td>
                  <td>{money(z.price)}</td><td>{z.freeFrom == null ? '—' : money(z.freeFrom)}</td><td>{money(z.minOrderAmount)}</td>
                  <td><span className={z.isActive ? 'pill ok' : 'pill bad'}>{z.isActive ? t('Активна') : t('Отключена')}</span></td>
                  {manage && (
                    <td className="adm-inline">
                      <button type="button" className="adm-linkbtn" aria-label={t('Изменить зону {name}', { name: z.name })} onClick={() => setEditing(z)}>{t('Изменить')}</button>
                      <button type="button" className="adm-linkbtn" aria-label={t('Удалить зону {name}', { name: z.name })} onClick={() => { if (window.confirm(t('Удалить зону «{name}» вместе со слотами?', { name: z.name }))) del.mutate(z.id) }}>{t('Удалить')}</button>
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      {zones.length > 0 && can('delivery.slots.manage') && <Slots zones={zones} />}
    </>
  )
}
