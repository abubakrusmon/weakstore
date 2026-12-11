import { useState, type ChangeEvent, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { PhoneInput } from '@/shared/ui/PhoneInput'
import { ApiError } from '@/shared/api/client'
import { authApi } from './authApi'
import { useAuth } from './AuthContext'
import { messageOf } from './errors'
import { isTjDigits, tjPhone } from './roles'
import './auth.css'
import { useI18n } from '@/shared/i18n/I18n'

export function RegisterPage() {
  const { t } = useI18n()
  const { accept } = useAuth()
  const nav = useNavigate()
  const [f, setF] = useState({ name: '', phone: '', email: '', password: '', repeat: '' })
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const set = (k: keyof typeof f) => (e: ChangeEvent<HTMLInputElement>) => setF({ ...f, [k]: e.target.value })

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setError(''); setFieldErrors({})
    if (!isTjDigits(f.phone)) return setFieldErrors({ phone: t('Введите 9 цифр номера после +992') })
    if (!/^\S+@\S+\.\S+$/.test(f.email.trim())) return setFieldErrors({ email: t('Укажите e-mail — на него придёт код подтверждения') })
    if (f.password.length < 8) return setFieldErrors({ password: t('Минимум 8 символов') })
    if (f.password !== f.repeat) return setFieldErrors({ repeat: t('Пароли не совпадают') })
    setBusy(true)
    try {
      const r = await authApi.register({
        name: f.name.trim(), password: f.password,
        phone: tjPhone(f.phone), email: f.email.trim(),
      })
      const o = await accept(r)
      // Сразу просим подтвердить e-mail 6-значным кодом из письма.
      nav(o.kind === 'done' ? '/confirm-email' : '/', { replace: true })
    } catch (err) {
      setError(messageOf(err))
      if (err instanceof ApiError && err.errors) {
        setFieldErrors(Object.fromEntries(Object.entries(err.errors).map(([k, v]) => [k.toLowerCase(), v[0]])))
      }
    } finally { setBusy(false) }
  }

  return (
    <section className="auth">
      <h1>{t('Регистрация')}</h1>
      <p className="sub">{t('Аккаунт нужен для заказов, адресов и истории покупок.')}</p>
      <form onSubmit={submit} noValidate>
        <Input label={t('Имя')} autoComplete="name" value={f.name} onChange={set('name')} error={fieldErrors.name} required />
        <PhoneInput label={t('Телефон')} value={f.phone} onChange={(d) => setF({ ...f, phone: d })} error={fieldErrors.phone} required />
        <Input label="E-mail" type="email" autoComplete="email" value={f.email} onChange={set('email')} error={fieldErrors.email} required />
        <Input label={t('Пароль')} type="password" autoComplete="new-password" value={f.password} onChange={set('password')} error={fieldErrors.password} required />
        <Input label={t('Повторите пароль')} type="password" autoComplete="new-password" value={f.repeat} onChange={set('repeat')} error={fieldErrors.repeat} required />
        {error && <p role="alert" className="form-error">{error}</p>}
        <Button type="submit" full disabled={busy}>{t('Создать аккаунт')}</Button>
      </form>
      <div className="links"><span>{t('Уже есть аккаунт?')}</span><Link to="/login">{t('Войти')}</Link></div>
    </section>
  )
}
