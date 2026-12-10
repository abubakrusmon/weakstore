import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { isTjDigits, tjPhone } from '@/features/auth/roles'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { PhoneInput } from '@/shared/ui/PhoneInput'
import { dateTime } from '@/shared/lib/format'
import { adminApi } from './adminApi'

export function AdminsPage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['adm-admins'], queryFn: () => adminApi.admins(), retry: false })
  const [open, setOpen] = useState(false)
  const [name, setName] = useState('')
  const [email, setEmail] = useState('')
  const [phone, setPhone] = useState('')
  const [pw, setPw] = useState('')
  const [err, setErr] = useState('')
  const [notice, setNotice] = useState('')
  const refresh = () => qc.invalidateQueries({ queryKey: ['adm-admins'] })

  const create = useMutation({
    mutationFn: () => adminApi.createAdmin({ name: name.trim(), email: email.trim() || null, phone: phone ? tjPhone(phone) : null, isSuperAdmin: false, confirmPassword: pw }),
    onSuccess: (r) => { setNotice(`Администратор «${r.admin.name}» создан. Временный пароль: ${r.temporaryPassword} — он показывается один раз.`); setOpen(false); setName(''); setEmail(''); setPhone(''); setPw(''); setErr(''); void refresh() },
    onError: (e) => setErr(messageOf(e)),
  })
  const block = useMutation({ mutationFn: (v: { id: string; block: boolean }) => adminApi.blockAdmin(v.id, v.block), onSuccess: () => void refresh(), onError: (e) => setErr(messageOf(e)) })
  const reset = useMutation({
    mutationFn: adminApi.resetAdminPassword,
    onSuccess: (r) => setNotice(`Новый временный пароль: ${r.temporaryPassword} — он показывается один раз.`), onError: (e) => setErr(messageOf(e)),
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!name.trim()) { setErr('Укажите имя'); return }
    if (!email.trim() && !phone) { setErr('Укажите e-mail или телефон'); return }
    if (phone && !isTjDigits(phone)) { setErr('Укажите 9 цифр номера'); return }
    if (!pw) { setErr('Введите свой пароль для подтверждения'); return }
    setErr(''); create.mutate()
  }

  return (
    <>
      <div className="adm-head"><h1>Администраторы</h1>{!open && <Button onClick={() => { setOpen(true); setNotice('') }}>Добавить администратора</Button>}</div>
      <p className="adm-muted">Права доступа новому админу настраиваются отдельно — пока он видит только то, что разрешено его ролью.</p>
      {notice && <div className="adm-notice" role="status">{notice}<button type="button" onClick={() => setNotice('')}>Закрыть</button></div>}
      {open && (
        <form className="acc-form" onSubmit={submit} noValidate aria-label="Новый администратор">
          <Input label="Имя" value={name} onChange={(e) => setName(e.target.value)} />
          <Input label="E-mail" type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
          <PhoneInput label="Телефон (необязательно)" value={phone} onChange={setPhone} />
          <Input label="Ваш пароль (подтверждение)" type="password" value={pw} onChange={(e) => setPw(e.target.value)} autoComplete="current-password" />
          {err && <p role="alert" className="form-error">{err}</p>}
          <div className="acc-actions"><Button type="submit" disabled={create.isPending}>Создать</Button><Button variant="secondary" onClick={() => { setOpen(false); setErr('') }}>Отмена</Button></div>
        </form>
      )}
      {!open && err && <p role="alert" className="form-error">{err}</p>}
      {q.isPending && <p aria-busy="true">Загрузка…</p>}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>Имя</th><th>Контакты</th><th>Роль</th><th>Последний вход</th><th>Статус</th><th></th></tr></thead>
            <tbody>
              {q.data.map((a) => (
                <tr key={a.id}>
                  <td>{a.name}</td><td>{a.email ?? '—'}<div className="adm-muted">{a.phone ?? ''}</div></td>
                  <td>{a.type === 'SuperAdmin' ? 'Супер-админ' : 'Админ'}</td>
                  <td>{a.lastLoginAt ? dateTime(a.lastLoginAt) : '—'}</td>
                  <td>{a.isBlocked ? <span className="pill">Заблокирован</span> : 'Активен'}</td>
                  <td>{a.type === 'Admin' && <span className="adm-inline">
                    <button type="button" className="adm-linkbtn" onClick={() => block.mutate({ id: a.id, block: !a.isBlocked })}>{a.isBlocked ? 'Разблокировать' : 'Заблокировать'}</button>
                    <button type="button" className="adm-linkbtn" onClick={() => { if (window.confirm('Сбросить пароль?')) reset.mutate(a.id) }}>Сбросить пароль</button>
                  </span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  )
}
