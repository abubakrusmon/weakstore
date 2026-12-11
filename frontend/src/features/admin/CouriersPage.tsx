import { Select } from '@/shared/ui/Select'
import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { isTjDigits, tjPhone } from '@/features/auth/roles'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { PhoneInput } from '@/shared/ui/PhoneInput'
import { adminApi, courierStatusLabel, transportLabel, type Courier } from './adminApi'
import { Tariffs } from './Tariffs'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'

export function CouriersPage() {
  const { t } = useI18n()
  const { can } = useAuth()
  const qc = useQueryClient()
  const manage = can('couriers.manage')
  const q = useQuery({ queryKey: ['adm-couriers'], queryFn: adminApi.couriers, retry: false })
  const [open, setOpen] = useState(false)
  const [name, setName] = useState('')
  const [phone, setPhone] = useState('')
  const [email, setEmail] = useState('')
  const [transport, setTransport] = useState<Courier['transport']>('OnFoot')
  const [err, setErr] = useState('')
  const [created, setCreated] = useState<{ name: string; password: string; reset?: boolean } | null>(null)

  const refresh = () => qc.invalidateQueries({ queryKey: ['adm-couriers'] })
  const create = useMutation({
    mutationFn: () => adminApi.createCourier({ name: name.trim(), phone: tjPhone(phone), email: email.trim() || null, transport, zoneIds: [] }),
    onSuccess: (r) => { setCreated({ name: r.courier.name, password: r.temporaryPassword }); setOpen(false); setName(''); setPhone(''); setEmail(''); setErr(''); void refresh() },
    onError: (e) => setErr(messageOf(e)),
  })
  const block = useMutation({ mutationFn: (v: { id: string; block: boolean }) => adminApi.blockCourier(v.id, v.block), onSuccess: () => void refresh(), onError: (e) => setErr(messageOf(e)) })
  const reset = useMutation({
    mutationFn: (c: Courier) => adminApi.resetCourierPassword(c.id),
    onSuccess: (r, c) => { setCreated({ name: c.name, password: r.temporaryPassword, reset: true }); setErr('') },
    onError: (e) => setErr(messageOf(e)),
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!name.trim()) { setErr(t('Укажите имя курьера')); return }
    if (!isTjDigits(phone)) { setErr(t('Укажите 9 цифр номера')); return }
    setErr(''); create.mutate()
  }

  return (
    <>
      <div className="adm-head">
        <h1>{t('Курьеры')}</h1>
        {manage && !open && <Button onClick={() => { setOpen(true); setCreated(null) }}>{t('Добавить курьера')}</Button>}
      </div>
      {created && (
        <div className="adm-notice" role="status">
          {created.reset ? t('Пароль курьера «{name}» сброшен.', { name: created.name }) : t('Курьер «{name}» создан.', { name: created.name })} {t('Временный пароль:')} <strong>{created.password}</strong>{t('. Он показывается один раз — передайте его курьеру.')}
          <button type="button" onClick={() => setCreated(null)}>{t('Закрыть')}</button>
        </div>
      )}
      {open && (
        <form className="acc-form" onSubmit={submit} noValidate aria-label={t('Новый курьер')}>
          <Input label={t('Имя')} value={name} onChange={(e) => setName(e.target.value)} />
          <PhoneInput label={t('Телефон курьера')} value={phone} onChange={setPhone} />
          <Input label={t('E-mail (необязательно)')} type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
          <div className="field">
            <label htmlFor="tr">{t('Транспорт')}</label>
            <Select id="tr" className="co-select" value={transport} onChange={(e) => setTransport(e.target.value as Courier['transport'])}>
              <option value="OnFoot">{t('Пешком')}</option><option value="Bicycle">{t('Велосипед')}</option><option value="Car">{t('Авто')}</option>
            </Select>
          </div>
          {err && <p role="alert" className="form-error">{err}</p>}
          <div className="acc-actions">
            <Button type="submit" aria-busy={create.isPending} disabled={create.isPending}>{t('Создать')}</Button>
            <Button variant="secondary" onClick={() => { setOpen(false); setErr('') }}>{t('Отмена')}</Button>
          </div>
        </form>
      )}
      {!open && err && <p role="alert" className="form-error">{err}</p>}
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.length === 0 ? <Empty icon="courier">{t('Курьеров пока нет.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Имя')}</th><th>{t('Телефон')}</th><th>{t('Транспорт')}</th><th>{t('Статус')}</th><th>{t('Рейтинг')}</th>{manage && <th></th>}</tr></thead>
            <tbody>
              {q.data.map((c) => (
                <tr key={c.id}>
                  <td><Link to={`/admin/couriers/${c.id}`} className="acc-link">{c.name}</Link></td><td>{c.phone ?? '—'}</td><td>{t(transportLabel(c.transport))}</td>
                  <td>{c.isBlocked ? <span className="pill">{t('Заблокирован')}</span> : t(courierStatusLabel(c.status))}</td>
                  <td>{c.rating ? c.rating.toFixed(1) : '—'}</td>
                  {manage && <td><span className="adm-inline">
                    <button type="button" className="adm-linkbtn" disabled={reset.isPending} aria-label={`${t('Сбросить пароль')}: ${c.name}`}
                      onClick={() => { if (window.confirm(t('Сбросить пароль курьера «{name}»? Старый перестанет работать.', { name: c.name }))) reset.mutate(c) }}>{t('Сбросить пароль')}</button>
                    <button type="button" className="adm-linkbtn" onClick={() => block.mutate({ id: c.id, block: !c.isBlocked })}>{c.isBlocked ? t('Разблокировать') : t('Заблокировать')}</button>
                  </span></td>}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      {can('couriers.tariffs') && <Tariffs />}
    </>
  )
}
