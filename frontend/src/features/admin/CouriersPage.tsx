import { Select } from '@/shared/ui/Select'
import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { isTjDigits, tjPhone } from '@/features/auth/roles'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { PhoneInput } from '@/shared/ui/PhoneInput'
import { adminApi, courierStatusLabel, transportLabel, type Courier } from './adminApi'

export function CouriersPage() {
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
  const [created, setCreated] = useState<{ name: string; password: string } | null>(null)

  const refresh = () => qc.invalidateQueries({ queryKey: ['adm-couriers'] })
  const create = useMutation({
    mutationFn: () => adminApi.createCourier({ name: name.trim(), phone: tjPhone(phone), email: email.trim() || null, transport, zoneIds: [] }),
    onSuccess: (r) => { setCreated({ name: r.courier.name, password: r.temporaryPassword }); setOpen(false); setName(''); setPhone(''); setEmail(''); setErr(''); void refresh() },
    onError: (e) => setErr(messageOf(e)),
  })
  const block = useMutation({ mutationFn: (v: { id: string; block: boolean }) => adminApi.blockCourier(v.id, v.block), onSuccess: () => void refresh(), onError: (e) => setErr(messageOf(e)) })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!name.trim()) { setErr('Укажите имя курьера'); return }
    if (!isTjDigits(phone)) { setErr('Укажите 9 цифр номера'); return }
    setErr(''); create.mutate()
  }

  return (
    <>
      <div className="adm-head">
        <h1>Курьеры</h1>
        {manage && !open && <Button onClick={() => { setOpen(true); setCreated(null) }}>Добавить курьера</Button>}
      </div>
      {created && (
        <div className="adm-notice" role="status">
          Курьер «{created.name}» создан. Временный пароль: <strong>{created.password}</strong>. Он показывается один раз — передайте его курьеру.
          <button type="button" onClick={() => setCreated(null)}>Закрыть</button>
        </div>
      )}
      {open && (
        <form className="acc-form" onSubmit={submit} noValidate aria-label="Новый курьер">
          <Input label="Имя" value={name} onChange={(e) => setName(e.target.value)} />
          <PhoneInput label="Телефон курьера" value={phone} onChange={setPhone} />
          <Input label="E-mail (необязательно)" type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
          <div className="field">
            <label htmlFor="tr">Транспорт</label>
            <Select id="tr" className="co-select" value={transport} onChange={(e) => setTransport(e.target.value as Courier['transport'])}>
              <option value="OnFoot">Пешком</option><option value="Bicycle">Велосипед</option><option value="Car">Авто</option>
            </Select>
          </div>
          {err && <p role="alert" className="form-error">{err}</p>}
          <div className="acc-actions">
            <Button type="submit" disabled={create.isPending}>Создать</Button>
            <Button variant="secondary" onClick={() => { setOpen(false); setErr('') }}>Отмена</Button>
          </div>
        </form>
      )}
      {!open && err && <p role="alert" className="form-error">{err}</p>}
      {q.isPending && <p aria-busy="true">Загрузка…</p>}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.length === 0 ? <p className="adm-muted">Курьеров пока нет.</p> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>Имя</th><th>Телефон</th><th>Транспорт</th><th>Статус</th><th>Рейтинг</th>{manage && <th></th>}</tr></thead>
            <tbody>
              {q.data.map((c) => (
                <tr key={c.id}>
                  <td>{c.name}</td><td>{c.phone ?? '—'}</td><td>{transportLabel(c.transport)}</td>
                  <td>{c.isBlocked ? <span className="pill">Заблокирован</span> : courierStatusLabel(c.status)}</td>
                  <td>{c.rating ? c.rating.toFixed(1) : '—'}</td>
                  {manage && <td><button type="button" className="adm-linkbtn" onClick={() => block.mutate({ id: c.id, block: !c.isBlocked })}>{c.isBlocked ? 'Разблокировать' : 'Заблокировать'}</button></td>}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
    </>
  )
}
