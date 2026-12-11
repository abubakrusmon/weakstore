import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { authApi } from './authApi'
import { messageOf } from './errors'
import './auth.css'
import { useI18n } from '@/shared/i18n/I18n'

export function ForgotPasswordPage() {
  const { t } = useI18n()
  const nav = useNavigate()
  const [email, setEmail] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError('')
    try {
      await authApi.forgot(email.trim())
      nav(`/reset-password?email=${encodeURIComponent(email.trim())}`)
    } catch (err) { setError(messageOf(err)) } finally { setBusy(false) }
  }

  return (
    <section className="auth">
      <h1>{t('Сброс пароля')}</h1>
      <p className="sub">{t('Укажите e-mail аккаунта — пришлём 6-значный код для смены пароля.')}</p>
      <form onSubmit={submit}>
        <Input label="E-mail" type="email" autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} required />
        {error && <p role="alert" className="form-error">{error}</p>}
        <Button type="submit" full disabled={busy}>{t('Отправить код')}</Button>
      </form>
      <div className="links"><Link to="/login">{t('Назад ко входу')}</Link></div>
    </section>
  )
}
