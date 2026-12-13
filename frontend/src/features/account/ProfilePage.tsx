import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { PushButton } from '@/shared/ui/PushButton'
import { accountApi } from './accountApi'
import { useI18n } from '@/shared/i18n/I18n'
import { ProfileExtras } from '@/features/shopper/ProfileExtras'

export function ProfilePage() {
  const { t } = useI18n()
  const { user, updateUser } = useAuth()
  const [name, setName] = useState(user?.name ?? '')
  const [email, setEmail] = useState(user?.email ?? '')
  const [msg, setMsg] = useState('')
  const [err, setErr] = useState('')
  const [oldPw, setOldPw] = useState('')
  const [newPw, setNewPw] = useState('')
  const [pwMsg, setPwMsg] = useState('')
  const [pwErr, setPwErr] = useState('')

  const saveProfile = async (e: FormEvent) => {
    e.preventDefault(); setMsg(''); setErr('')
    if (!name.trim()) { setErr(t('Укажите имя')); return }
    try {
      const u = await accountApi.updateProfile(name.trim(), email.trim() || null)
      updateUser(u); setMsg(t('Профиль сохранён.'))
    } catch (x) { setErr(messageOf(x)) }
  }
  const savePassword = async (e: FormEvent) => {
    e.preventDefault(); setPwMsg(''); setPwErr('')
    if (newPw.length < 8) { setPwErr(t('Новый пароль — не короче 8 символов')); return }
    try { await accountApi.changePassword(oldPw, newPw); setOldPw(''); setNewPw(''); setPwMsg(t('Пароль изменён.')) } catch (x) { setPwErr(messageOf(x)) }
  }

  return (
    <div className="acc-profile">
      <form className="acc-form" onSubmit={(e) => void saveProfile(e)} noValidate aria-label={t('Профиль')}>
        <h2>{t('Данные')}</h2>
        <Input label={t('Имя')} value={name} onChange={(e) => setName(e.target.value)} autoComplete="name" />
        <Input label="E-mail" type="email" value={email} onChange={(e) => setEmail(e.target.value)} autoComplete="email" />
        {user?.email && !user.emailConfirmed && <p className="co-note">{t('E-mail не подтверждён.')} <Link to="/confirm-email" className="acc-link">{t('Подтвердить кодом')}</Link></p>}
        <p className="co-note">{t('Телефон')}: {user?.phone ?? '—'}</p>
        {err && <p role="alert" className="form-error">{err}</p>}
        {msg && <p role="status">{msg}</p>}
        <Button type="submit">{t('Сохранить')}</Button>
      </form>

      <form className="acc-form" onSubmit={(e) => void savePassword(e)} noValidate aria-label={t('Смена пароля')}>
        <h2>{t('Пароль')}</h2>
        <Input label={t('Текущий пароль')} type="password" value={oldPw} onChange={(e) => setOldPw(e.target.value)} autoComplete="current-password" />
        <Input label={t('Новый пароль')} type="password" value={newPw} onChange={(e) => setNewPw(e.target.value)} autoComplete="new-password" />
        {pwErr && <p role="alert" className="form-error">{pwErr}</p>}
        {pwMsg && <p role="status">{pwMsg}</p>}
        <Button type="submit">{t('Изменить пароль')}</Button>
      </form>

      <PushButton />

      <section className="acc-form">
        <h2>{t('Защита входа')}</h2>
        <p className="co-note">{t('Двухфакторная проверка')}: {user?.twoFactorEnabled ? t('включена') : t('выключена')}.</p>
        {!user?.twoFactorEnabled && <Link to="/2fa/setup" className="btn btn-secondary">{t('Включить двухфакторную проверку')}</Link>}
      </section>

      <ProfileExtras />
    </div>
  )
}
