import { useState, type FormEvent } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router-dom'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { authApi } from './authApi'
import { useAuth } from './AuthContext'
import { messageOf } from './errors'
import './auth.css'
import { useI18n } from '@/shared/i18n/I18n'

export function TwoFactorPage() {
  const { t } = useI18n()
  const { accept } = useAuth()
  const nav = useNavigate()
  const state = useLocation().state as { challengeToken?: string; from?: string } | null
  const [code, setCode] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  if (!state?.challengeToken) return <Navigate to="/login" replace />

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError('')
    try {
      const o = await accept(await authApi.verifyTwoFactor(state.challengeToken!, code.trim()))
      nav(o.kind === 'done' ? (state.from ?? o.to) : '/2fa/setup', { replace: true })
    } catch (err) { setError(messageOf(err)) } finally { setBusy(false) }
  }

  return (
    <section className="auth">
      <h1>{t('Код подтверждения')}</h1>
      <p className="sub">{t('Введите 6-значный код из приложения-аутентификатора или резервный код.')}</p>
      <form onSubmit={submit}>
        <Input label={t('Код')} inputMode="numeric" autoComplete="one-time-code" value={code} onChange={(e) => setCode(e.target.value)} required />
        {error && <p role="alert" className="form-error">{error}</p>}
        <Button type="submit" full disabled={busy}>{t('Подтвердить')}</Button>
      </form>
    </section>
  )
}
