import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { Select } from '@/shared/ui/Select'
import { useI18n } from '@/shared/i18n/I18n'
import { store } from '@/shared/config/store'
import { adminApi, type RoleTemplate } from './adminApi'
import { marketingApi } from './marketingApi'
import { superApi, type Effect, type FullAdmin, type Restriction } from './superApi'
import { Check, Choice, FormError, fromLocalInput, MultiPick, QueryState, Textarea, toLocalInput } from './ui'
import { Empty } from '@/shared/ui/Empty'

type Done = (message: string) => void

export function Roles({ templates, value, onChange }: { templates: RoleTemplate[]; value: string[]; onChange: (v: string[]) => void }) {
  const { t } = useI18n()
  if (templates.length === 0) return <Empty icon="users">{t('Шаблонов ролей пока нет.')}</Empty>
  return (
    <fieldset className="adm-roles">
      <legend>{t('Роли (что видит админ)')}</legend>
      {templates.map((r) => (
        <label key={r.id} className="co-choice">
          <input type="checkbox" checked={value.includes(r.id)} onChange={(e) => onChange(e.target.checked ? [...value, r.id] : value.filter((x) => x !== r.id))} />
          <span><strong>{r.name}</strong>{r.description && <small className="adm-muted"> — {r.description}</small>}</span>
        </label>
      ))}
    </fieldset>
  )
}

function Rights({ admin, templates, onDone }: { admin: FullAdmin; templates: RoleTemplate[]; onDone: Done }) {
  const { t } = useI18n()
  const [ids, setIds] = useState<string[]>(admin.roleTemplateIds ?? [])
  const [overrides, setOverrides] = useState<Record<string, Effect>>(() =>
    Object.fromEntries((admin.overrides ?? []).map((o) => [o.permission, o.effect as Effect])))
  const catalog = useQuery({ queryKey: ['adm-permission-catalog'], queryFn: superApi.catalog, retry: false })
  const save = useMutation({
    mutationFn: () => adminApi.setAdminPermissions(admin.id, ids, Object.entries(overrides).map(([permission, effect]) => ({ permission, effect }))),
    onSuccess: () => onDone(t('Права администратора «{name}» сохранены. Пусть он обновит страницу или войдёт заново.', { name: admin.name })),
  })
  const set = (code: string, value: string) => {
    const next = { ...overrides }
    if (value) next[code] = value as Effect
    else delete next[code]
    setOverrides(next)
  }
  const changed = Object.keys(overrides).length
  return (
    <>
      <Roles templates={templates} value={ids} onChange={setIds} />
      {ids.length === 0 && changed === 0 && <p className="adm-muted">{t('Без ролей админ ничего не увидит в панели.')}</p>}
      <details className="adm-overrides">
        <summary>{t('Отдельные права')}{changed > 0 && ` (${changed})`}</summary>
        <p className="adm-muted">{t('«Запретить» сильнее роли, «Разрешить» добавляет право сверх роли.')}</p>
        <QueryState q={catalog} />
        {catalog.data?.map((g) => (
          <fieldset key={g.module} className="adm-roles">
            <legend>{g.module}</legend>
            {g.items.map((p) => (
              <div key={p.code} className="adm-override">
                <span>{p.description}</span>
                <Select aria-label={p.description} value={overrides[p.code] ?? ''} onChange={(e) => set(p.code, e.target.value)}>
                  <option value="">{t('По ролям')}</option><option value="Allow">{t('Разрешить')}</option><option value="Deny">{t('Запретить')}</option>
                </Select>
              </div>
            ))}
          </fieldset>
        ))}
      </details>
      <FormError text={save.isError ? messageOf(save.error) : ''} />
      <div className="acc-actions">
        <Button aria-busy={save.isPending} disabled={save.isPending} onClick={() => { if (window.confirm(t('Изменить права администратора «{name}»?', { name: admin.name }))) save.mutate() }}>{t('Сохранить права')}</Button>
        <Button variant="secondary" onClick={() => onDone('')}>{t('Отмена')}</Button>
      </div>
    </>
  )
}

// Сервер хранит часы входа в UTC, а супер-админ мыслит местным временем магазина.
export const toUtcHour = (h: number) => (h - store.utcOffsetHours + 24) % 24
export const fromUtcHour = (h: number) => (h + store.utcOffsetHours) % 24

function Limits({ admin, onDone }: { admin: FullAdmin; onDone: Done }) {
  const { t } = useI18n()
  const r = admin.restriction
  const [warehouseIds, setWarehouses] = useState(r?.warehouseIds ?? [])
  const [zoneIds, setZones] = useState(r?.zoneIds ?? [])
  const [categoryIds, setCategories] = useState(r?.categoryIds ?? [])
  const [refund, setRefund] = useState(r?.maxRefundAmount != null ? String(r.maxRefundAmount) : '')
  const [discount, setDiscount] = useState(r?.maxDiscountPercent != null ? String(r.maxDiscountPercent) : '')
  const [expires, setExpires] = useState(toLocalInput(r?.accessExpiresAt))
  const [from, setFrom] = useState(r?.allowedHourFromUtc != null ? String(fromUtcHour(r.allowedHourFromUtc)) : '')
  const [to, setTo] = useState(r?.allowedHourToUtc != null ? String(fromUtcHour(r.allowedHourToUtc % 24) || 24) : '')
  const [ips, setIps] = useState((r?.allowedIps ?? []).join('\n'))
  const [err, setErr] = useState('')
  const warehouses = useQuery({ queryKey: ['adm-warehouses'], queryFn: adminApi.warehouses, retry: false })
  const zones = useQuery({ queryKey: ['adm-zones'], queryFn: adminApi.zones, retry: false })
  const categories = useQuery({ queryKey: ['adm-categories'], queryFn: marketingApi.categories, retry: false })
  const save = useMutation({
    mutationFn: (b: Restriction) => superApi.setRestrictions(admin.id, b),
    onSuccess: () => onDone(t('Ограничения администратора «{name}» сохранены.', { name: admin.name })),
    onError: (e) => setErr(messageOf(e)),
  })
  const number = (v: string) => (v.trim() === '' ? null : Number(v.replace(',', '.')))
  const submit = (e: FormEvent) => {
    e.preventDefault()
    const maxRefundAmount = number(refund), maxDiscountPercent = number(discount), f = number(from), till = number(to)
    if (maxRefundAmount !== null && !(maxRefundAmount >= 0)) return setErr(t('Лимит возврата не может быть отрицательным.'))
    if (maxDiscountPercent !== null && !(Number.isInteger(maxDiscountPercent) && maxDiscountPercent >= 0 && maxDiscountPercent <= 100)) return setErr(t('Лимит скидки — целое число от 0 до 100.'))
    if ((f === null) !== (till === null)) return setErr(t('Укажите обе границы часов или оставьте пустыми.'))
    if (f !== null && till !== null && !(Number.isInteger(f) && Number.isInteger(till) && f >= 0 && f <= 23 && till >= 0 && till <= 24 && f % 24 !== till % 24))
      return setErr(t('Часы — от 0 до 24, начало и конец должны различаться.'))
    if (!window.confirm(t('Изменить ограничения администратора «{name}»?', { name: admin.name }))) return
    setErr('')
    save.mutate({
      warehouseIds, zoneIds, categoryIds, maxRefundAmount, maxDiscountPercent, accessExpiresAt: fromLocalInput(expires),
      allowedHourFromUtc: f === null ? null : toUtcHour(f), allowedHourToUtc: till === null ? null : toUtcHour(till),
      allowedIps: ips.split(/[\n,]/).map((x) => x.trim()).filter(Boolean),
    })
  }
  return (
    <form className="adm-form" onSubmit={submit} noValidate aria-label={t('Ограничения')}>
      <p className="adm-muted">{t('Пустой список или поле — без ограничения.')}</p>
      <MultiPick legend={t('Склады')} options={(warehouses.data ?? []).map((w) => ({ id: w.id, label: w.name }))} value={warehouseIds} onChange={setWarehouses} />
      <MultiPick legend={t('Зоны доставки')} options={(zones.data ?? []).map((z) => ({ id: z.id, label: z.name }))} value={zoneIds} onChange={setZones} />
      <MultiPick legend={t('Категории')} options={(categories.data ?? []).map((c) => ({ id: c.id, label: c.name }))} value={categoryIds} onChange={setCategories} />
      <Input label={t('Лимит возврата, сом.')} inputMode="decimal" value={refund} onChange={(e) => setRefund(e.target.value)} />
      <Input label={t('Лимит скидки, %')} inputMode="numeric" value={discount} onChange={(e) => setDiscount(e.target.value)} />
      <Input label={t('Вход с часа ({city})', { city: store.city })} inputMode="numeric" value={from} onChange={(e) => setFrom(e.target.value)} />
      <Input label={t('Вход до часа ({city})', { city: store.city })} inputMode="numeric" value={to} onChange={(e) => setTo(e.target.value)} />
      <Textarea label={t('Разрешённые IP (по одному в строке)')} value={ips} onChange={(e) => setIps(e.target.value)} />
      <Input label={t('Доступ действует до')} type="datetime-local" value={expires} onChange={(e) => setExpires(e.target.value)} />
      <FormError text={err} />
      <div className="acc-actions">
        <Button type="submit" aria-busy={save.isPending} disabled={save.isPending}>{t('Сохранить ограничения')}</Button>
        <Button variant="secondary" onClick={() => onDone('')}>{t('Отмена')}</Button>
      </div>
    </form>
  )
}

const sourceName: Record<string, string> = { super_admin: 'супер-админ', denied: 'запрещено лично', individual: 'выдано лично', template: 'из роли', none: 'не выдано' }

function PreviewTab({ admin }: { admin: FullAdmin }) {
  const { t } = useI18n()
  const q = useQuery({ queryKey: ['adm-preview', admin.id], queryFn: () => superApi.preview(admin.id), retry: false, gcTime: 0 })
  const p = q.data
  if (!p) return <QueryState q={q} />
  const rows = p.permissions.filter((x) => x.granted || x.source === 'denied')
  return (
    <div className="adm-list">
      {!p.canSignIn && <p role="alert" className="form-error">{t(p.signInBlockedReason === 'access_expired' ? 'Вход закрыт: срок доступа истёк.' : 'Вход закрыт: учётная запись заблокирована.')}</p>}
      {p.warnings.map((w) => <p key={w} className="pill warn">{w}</p>)}
      <p><strong>{t('Разделы меню:')}</strong> {p.sections.map((s) => s.title).join(', ') || '—'}</p>
      {rows.length === 0 ? <Empty icon="users">{t('Прав нет.')}</Empty> : (
        <ul className="adm-rows">
          {rows.map((x) => (
            <li key={x.code}><span>{x.module}: {x.description}</span>
              <span className={'pill ' + (x.granted ? 'ok' : 'bad')}>{t(sourceName[x.source] ?? x.source)}{x.templates.length > 0 && x.granted ? ` · ${x.templates.join(', ')}` : ''}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

function Copy({ admin, admins, onDone }: { admin: FullAdmin; admins: FullAdmin[]; onDone: Done }) {
  const { t } = useI18n()
  const [source, setSource] = useState('')
  const [withLimits, setWithLimits] = useState(false)
  const copy = useMutation({
    mutationFn: () => superApi.copyPermissions(admin.id, source, withLimits),
    onSuccess: () => onDone(t('Права скопированы администратору «{name}».', { name: admin.name })),
  })
  const run = () => {
    const from = admins.find((a) => a.id === source)
    if (from && window.confirm(t('Заменить права «{name}» правами «{from}»?', { name: admin.name, from: from.name }))) copy.mutate()
  }
  return (
    <>
      <Choice label={t('Взять права у')} value={source} onChange={setSource}>
        <option value="">{t('Выберите администратора')}</option>
        {admins.filter((a) => a.type === 'Admin' && a.id !== admin.id).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
      </Choice>
      <Check label={t('Скопировать и ограничения')} checked={withLimits} onChange={setWithLimits} />
      <FormError text={copy.isError ? messageOf(copy.error) : ''} />
      <div className="acc-actions">
        <Button disabled={!source || copy.isPending} onClick={run}>{t('Скопировать права')}</Button>
        <Button variant="secondary" onClick={() => onDone('')}>{t('Отмена')}</Button>
      </div>
    </>
  )
}

const tabs = [['rights', 'Права'], ['limits', 'Ограничения'], ['preview', 'Предпросмотр'], ['copy', 'Копирование']] as const

export function AccessEditor({ admin, admins, templates, onDone }: { admin: FullAdmin; admins: FullAdmin[]; templates: RoleTemplate[]; onDone: Done }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [tab, setTab] = useState<(typeof tabs)[number][0]>('rights')
  const done: Done = (message) => { if (message) void qc.invalidateQueries({ queryKey: ['adm-preview', admin.id] }); onDone(message) }
  return (
    <section className="adm-panel" aria-label={t('Права: {name}', { name: admin.name })}>
      <h2>{t('Права: {name}', { name: admin.name })}</h2>
      <div className="adm-seg" role="group" aria-label={t('Настройка доступа')}>
        {tabs.map(([key, title]) => <button key={key} type="button" className={tab === key ? 'on' : ''} aria-pressed={tab === key} onClick={() => setTab(key)}>{t(title)}</button>)}
      </div>
      {tab === 'rights' && <Rights admin={admin} templates={templates} onDone={done} />}
      {tab === 'limits' && <Limits admin={admin} onDone={done} />}
      {tab === 'preview' && <PreviewTab admin={admin} />}
      {tab === 'copy' && <Copy admin={admin} admins={admins} onDone={done} />}
    </section>
  )
}
