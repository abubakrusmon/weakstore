import { useState, type FormEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { Button } from '@/shared/ui/Button'
import { CodeInput } from '@/shared/ui/CodeInput'
import { Input } from '@/shared/ui/Input'
import { PhoneInput } from '@/shared/ui/PhoneInput'
import { authApi } from './authApi'
import { useAuth, type Outcome } from './AuthContext'
import { messageOf } from './errors'
import { isTjDigits, tjPhone } from './roles'
import './auth.css'
import { useI18n } from '@/shared/i18n/I18n'

export function LoginPage() {
  const { t } = useI18n()
  const { accept } = useAuth()
  const nav = useNavigate()
  const from = (useLocation().state as { from?: string } | null)?.from
  const [mode, setMode] = useState<'password' | 'sms'>('password')
  const [login, setLogin] = useState('')
  const [password, setPassword] = useState('')
  const [phone, setPhone] = useState('')
  const [code, setCode] = useState('')
  const [sent, setSent] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const go = (o: Outcome) => {
    if (o.kind === 'twoFactor') nav('/login/2fa', { state: { challengeToken: o.challengeToken, from } })
    else if (o.kind === 'setupTwoFactor') nav('/2fa/setup')
    else nav(from && from !== '/login' ? from : o.to, { replace: true })
  }

  const run = async (fn: () => Promise<void>) => {
    setBusy(true); setError('')
    try { await fn() } catch (e) { setError(messageOf(e)) } finally { setBusy(false) }
  }

  const submitPassword = (e: FormEvent) => { e.preventDefault(); void run(async () => go(await accept(await authApi.login(login.trim(), password)))) }
  const sendCode = (e: FormEvent) => {
    e.preventDefault()
    if (!isTjDigits(phone)) return setError(t('Введите 9 цифр номера после +992'))
    void run(async () => { await authApi.sendOtp(tjPhone(phone)); setSent(true) })
  }
  const submitCode = (e: FormEvent) => { e.preventDefault(); void run(async () => go(await accept(await authApi.verifyOtp(tjPhone(phone), code.trim())))) }

  return (
    <section className="auth">
      <h1>{t('Вход')}</h1>
      <p className="sub">{t('Войдите, чтобы видеть заказы и оформлять покупки быстрее.')}</p>
      <div className="tabs" role="tablist" aria-label={t('Способ входа')}>
        <button type="button" role="tab" className="tab" aria-selected={mode === 'password'} onClick={() => setMode('password')}>{t('По паролю')}</button>
        <button type="button" role="tab" className="tab" aria-selected={mode === 'sms'} onClick={() => setMode('sms')}>{t('По SMS')}</button>
      </div>

      {mode === 'password' ? (
        <form onSubmit={submitPassword}>
          <Input label={t('Телефон или e-mail')} autoComplete="username" value={login} onChange={(e) => setLogin(e.target.value)} required />
          <Input label={t('Пароль')} type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required />
          {error && <p role="alert" className="form-error">{error}</p>}
          <Button type="submit" full disabled={busy}>{t('Войти')}</Button>
        </form>
      ) : !sent ? (
        <form onSubmit={sendCode}>
          <PhoneInput label={t('Телефон')} value={phone} onChange={setPhone} required />
          {error && <p role="alert" className="form-error">{error}</p>}
          <Button type="submit" full disabled={busy}>{t('Получить код')}</Button>
        </form>
      ) : (
        <form onSubmit={submitCode}>
          <p className="notice">{t('Код отправлен на {p}', { p: tjPhone(phone) })}</p>
          <CodeInput label={t('Код из SMS')} value={code} onChange={setCode} autoFocus />
          {error && <p role="alert" className="form-error">{error}</p>}
          <Button type="submit" full disabled={busy || code.length !== 6}>{t('Войти')}</Button>
          <Button variant="secondary" full onClick={() => { setSent(false); setCode(''); setError('') }}>{t('Изменить номер')}</Button>
        </form>
      )}

      <div className="links">
        <Link to="/forgot-password">{t('Забыли пароль?')}</Link>
        <Link to="/register">{t('Создать аккаунт')}</Link>
      </div>
    </section>
  )
}
