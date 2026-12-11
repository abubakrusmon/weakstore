import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { Button } from '@/shared/ui/Button'
import { CodeInput } from '@/shared/ui/CodeInput'
import { ApiError } from '@/shared/api/client'
import { authApi } from './authApi'
import { useAuth } from './AuthContext'
import { messageOf } from './errors'
import { homeFor } from './roles'
import './auth.css'
import { useI18n } from '@/shared/i18n/I18n'

export function ConfirmEmailPage() {
  const { t } = useI18n()
  const { user, updateUser } = useAuth()
  const nav = useNavigate()
  const [code, setCode] = useState('')
  const [wait, setWait] = useState(0)
  const [info, setInfo] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const started = useRef(false)

  const send = useCallback(async () => {
    setError(''); setInfo('')
    try {
      const r = await authApi.sendEmailCode()
      setWait(r.resendAfterSeconds)
      setInfo(t('Мы отправили код на {e}. Он действует {m} минут.', { e: r.email, m: Math.round(r.expiresInSeconds / 60) }))
    } catch (err) {
      if (err instanceof ApiError && err.code === 'email_code_cooldown') {
        setWait(60)
        setInfo(t('Код уже отправлен. Проверьте почту, в том числе папку «Спам».'))
      } else setError(messageOf(err))
    }
  }, [])

  // Письмо уходит один раз при заходе на страницу.
  useEffect(() => {
    if (started.current || !user?.email || user.emailConfirmed) return
    started.current = true
    void send()
  }, [user, send])

  useEffect(() => {
    if (wait <= 0) return
    const t = setTimeout(() => setWait((w) => w - 1), 1000)
    return () => clearTimeout(t)
  }, [wait])

  if (!user) return null

  if (user.emailConfirmed) {
    return (
      <section className="auth">
        <h1>{t('E-mail подтверждён')}</h1>
        <p className="sub" role="status">{t('Адрес {e} подтверждён. Теперь мы можем присылать вам письма о заказах.', { e: user.email ?? '' })}</p>
        <Button full onClick={() => nav(homeFor(user.type), { replace: true })}>{t('Продолжить')}</Button>
      </section>
    )
  }

  if (!user.email) {
    return (
      <section className="auth">
        <h1>{t('Подтверждение e-mail')}</h1>
        <p className="sub">{t('В вашем профиле не указан e-mail. Добавьте его в личном кабинете, и мы пришлём код.')}</p>
        <div className="links"><Link to="/account">{t('Личный кабинет')}</Link></div>
      </section>
    )
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError('')
    try {
      updateUser(await authApi.confirmEmail(code))
    } catch (err) { setError(messageOf(err)) } finally { setBusy(false) }
  }

  return (
    <section className="auth">
      <h1>{t('Подтвердите e-mail')}</h1>
      <p className="sub">{t('Введите 6-значный код из письма, которое мы отправили на {e}.', { e: user.email ?? '' })}</p>
      <form onSubmit={submit} noValidate>
        <CodeInput label={t('Код из письма')} value={code} onChange={setCode} autoFocus />
        {info && <p role="status" className="form-info">{info}</p>}
        {error && <p role="alert" className="form-error">{error}</p>}
        <Button type="submit" full disabled={busy || code.length !== 6}>{t('Подтвердить')}</Button>
      </form>
      <div className="links">
        <button type="button" className="link-btn" disabled={wait > 0} onClick={() => void send()}>
          {wait > 0 ? t('Отправить код снова через {n} с', { n: wait }) : t('Отправить код снова')}
        </button>
        <Link to={homeFor(user.type)}>{t('Позже')}</Link>
      </div>
    </section>
  )
}
