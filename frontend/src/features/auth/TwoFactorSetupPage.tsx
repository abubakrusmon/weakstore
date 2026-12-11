import { useEffect, useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import type { TwoFactorSetup } from '@/shared/api/types'
import { authApi } from './authApi'
import { useAuth } from './AuthContext'
import { messageOf } from './errors'
import { homeFor } from './roles'
import './auth.css'
import { useI18n } from '@/shared/i18n/I18n'

export function TwoFactorSetupPage() {
  const { t } = useI18n()
  const { accept, user } = useAuth()
  const nav = useNavigate()
  const [setup, setSetup] = useState<TwoFactorSetup | null>(null)
  const [code, setCode] = useState('')
  const [codes, setCodes] = useState<string[] | null>(null)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => { authApi.setupTwoFactor().then(setSetup).catch((e) => setError(messageOf(e))) }, [])

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError('')
    try {
      const r = await authApi.enableTwoFactor(code.trim())
      await accept(r.auth)
      setCodes(r.recoveryCodes)
    } catch (err) { setError(messageOf(err)) } finally { setBusy(false) }
  }

  if (codes) {
    return (
      <section className="auth">
        <h1>{t('Резервные коды')}</h1>
        <p className="sub">{t('Сохраните их в надёжном месте: каждый код работает один раз, если потеряете телефон.')}</p>
        <ul className="codes" style={{ padding: 0 }}>{codes.map((c) => <li key={c}>{c}</li>)}</ul>
        <div style={{ height: 24 }} />
        <Button full onClick={() => nav(user ? homeFor(user.type) : '/', { replace: true })}>{t('Я сохранил коды')}</Button>
      </section>
    )
  }

  return (
    <section className="auth">
      <h1>{t('Настройка 2FA')}</h1>
      <p className="sub">{t('Для сотрудников вход защищён кодом из приложения (Google Authenticator, Authy и т. п.).')}</p>
      {setup && (
        <>
          <p>{t('Добавьте ключ в приложение вручную:')}</p>
          <p className="secret" data-testid="secret">{setup.secret}</p>
        </>
      )}
      <form onSubmit={submit} style={{ marginTop: 20 }}>
        <Input label={t('Код из приложения')} inputMode="numeric" value={code} onChange={(e) => setCode(e.target.value)} required />
        {error && <p role="alert" className="form-error">{error}</p>}
        <Button type="submit" full disabled={busy || !setup}>{t('Включить')}</Button>
      </form>
    </section>
  )
}
