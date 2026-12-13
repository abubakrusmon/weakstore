import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { isTjDigits, tjPhone } from '@/features/auth/roles'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { PhoneInput } from '@/shared/ui/PhoneInput'
import { dateTime } from '@/shared/lib/format'
import { adminApi } from './adminApi'
import { AccessEditor, Roles } from './AccessEditor'
import { superApi, type FullAdmin } from './superApi'
import { useI18n } from '@/shared/i18n/I18n'
import { AdminSessions } from './AdminSessions'
import { Skeleton } from '@/shared/ui/Skeleton'

export function AdminsPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['adm-admins'], queryFn: () => adminApi.admins(), retry: false })
  const [open, setOpen] = useState(false)
  const [name, setName] = useState('')
  const [email, setEmail] = useState('')
  const [phone, setPhone] = useState('')
  const [pw, setPw] = useState('')
  const [roleIds, setRoleIds] = useState<string[]>([])
  const [editing, setEditing] = useState<FullAdmin | null>(null)
  const [sessionsOf, setSessionsOf] = useState<{ id: string; name: string } | null>(null)
  const tq = useQuery({ queryKey: ['adm-role-templates'], queryFn: adminApi.roleTemplates, retry: false })
  const [err, setErr] = useState('')
  const [notice, setNotice] = useState('')
  const refresh = () => qc.invalidateQueries({ queryKey: ['adm-admins'] })

  const create = useMutation({
    mutationFn: () => adminApi.createAdmin({ name: name.trim(), email: email.trim() || null, phone: phone ? tjPhone(phone) : null, isSuperAdmin: false, confirmPassword: pw, roleTemplateIds: roleIds }),
    onSuccess: (r) => { setNotice(t('Администратор «{name}» создан. Временный пароль: {password} — он показывается один раз.', { name: r.admin.name, password: r.temporaryPassword })); setOpen(false); setName(''); setEmail(''); setPhone(''); setPw(''); setRoleIds([]); setErr(''); void refresh() },
    onError: (e) => setErr(messageOf(e)),
  })
  const remove = useMutation({ mutationFn: superApi.deleteAdmin, onSuccess: () => { setEditing(null); void refresh() }, onError: (e) => setErr(messageOf(e)) })
  const block = useMutation({ mutationFn: (v: { id: string; block: boolean }) => adminApi.blockAdmin(v.id, v.block), onSuccess: () => void refresh(), onError: (e) => setErr(messageOf(e)) })
  const reset = useMutation({
    mutationFn: adminApi.resetAdminPassword,
    onSuccess: (r) => setNotice(t('Новый временный пароль: {password} — он показывается один раз.', { password: r.temporaryPassword })), onError: (e) => setErr(messageOf(e)),
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!name.trim()) { setErr(t('Укажите имя')); return }
    if (!email.trim() && !phone) { setErr(t('Укажите e-mail или телефон')); return }
    if (phone && !isTjDigits(phone)) { setErr(t('Укажите 9 цифр номера')); return }
    if (!pw) { setErr(t('Введите свой пароль для подтверждения')); return }
    setErr(''); create.mutate()
  }

  return (
    <>
      <div className="adm-head"><h1>{t('Администраторы')}</h1>{!open && <Button onClick={() => { setOpen(true); setNotice('') }}>{t('Добавить администратора')}</Button>}</div>
      <p className="adm-muted">{t('Админ видит в панели только то, что разрешено выбранными ролями. Без ролей меню будет пустым.')}</p>
      {notice && <div className="adm-notice" role="status">{notice}<button type="button" onClick={() => setNotice('')}>{t('Закрыть')}</button></div>}
      {open && (
        <form className="acc-form" onSubmit={submit} noValidate aria-label={t('Новый администратор')}>
          <Input label={t('Имя')} value={name} onChange={(e) => setName(e.target.value)} />
          <Input label="E-mail" type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
          <PhoneInput label={t('Телефон (необязательно)')} value={phone} onChange={setPhone} />
          <Roles templates={tq.data ?? []} value={roleIds} onChange={setRoleIds} />
          <Input label={t('Ваш пароль (подтверждение)')} type="password" value={pw} onChange={(e) => setPw(e.target.value)} autoComplete="current-password" />
          {err && <p role="alert" className="form-error">{err}</p>}
          <div className="acc-actions"><Button type="submit" aria-busy={create.isPending} disabled={create.isPending}>{t('Создать')}</Button><Button variant="secondary" onClick={() => { setOpen(false); setErr('') }}>{t('Отмена')}</Button></div>
        </form>
      )}
      {editing && <AccessEditor key={editing.id} admin={editing} admins={q.data ?? []} templates={tq.data ?? []} onDone={(m) => { setEditing(null); if (m) { setNotice(m); void refresh() } }} />}
      {sessionsOf && <AdminSessions key={sessionsOf.id} admin={sessionsOf} onClose={() => setSessionsOf(null)} />}
      {!open && err && <p role="alert" className="form-error">{err}</p>}
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Имя')}</th><th>{t('Контакты')}</th><th>{t('Роль')}</th><th>{t('Права')}</th><th>{t('Последний вход')}</th><th>{t('Статус')}</th><th></th></tr></thead>
            <tbody>
              {q.data.map((a) => (
                <tr key={a.id}>
                  <td>{a.name}</td><td>{a.email ?? '—'}<div className="adm-muted">{a.phone ?? ''}</div></td>
                  <td>{a.type === 'SuperAdmin' ? t('Супер-админ') : t('Админ')}</td>
                  <td>{a.type === 'SuperAdmin' ? t('Все') : (a.roleTemplateIds ?? []).length === 0 ? <span className="pill warn">{t('Нет прав')}</span> : (a.roleTemplateIds ?? []).map((id) => tq.data?.find((r) => r.id === id)?.name ?? '…').join(', ')}</td>
                  <td>{a.lastLoginAt ? dateTime(a.lastLoginAt) : '—'}</td>
                  <td>{a.isBlocked ? <span className="pill">{t('Заблокирован')}</span> : t('Активен')}</td>
                  <td>{a.type === 'Admin' && <span className="adm-inline">
                    <button type="button" className="adm-linkbtn" aria-label={t('Права: {name}', { name: a.name })} onClick={() => { setEditing(a); setNotice('') }}>{t('Права')}</button>
                    <button type="button" className="adm-linkbtn" aria-label={t('Сессии: {name}', { name: a.name })} onClick={() => setSessionsOf({ id: a.id, name: a.name })}>{t('Сессии')}</button>
                    <button type="button" className="adm-linkbtn" onClick={() => { if (a.isBlocked || window.confirm(t('Заблокировать «{name}»?', { name: a.name }))) block.mutate({ id: a.id, block: !a.isBlocked }) }}>{a.isBlocked ? t('Разблокировать') : t('Заблокировать')}</button>
                    <button type="button" className="adm-linkbtn" onClick={() => { if (window.confirm(t('Сбросить пароль?'))) reset.mutate(a.id) }}>{t('Сбросить пароль')}</button>
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${a.name}`} onClick={() => { if (window.confirm(t('Удалить администратора «{name}»?', { name: a.name }))) remove.mutate(a.id) }}>{t('Удалить')}</button>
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
