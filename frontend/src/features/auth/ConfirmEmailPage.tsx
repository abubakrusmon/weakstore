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

export function ConfirmEmailPage() {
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
      setInfo(`Мы отправили код на ${r.email}. Он действует ${Math.round(r.expiresInSeconds / 60)} минут.`)
    } catch (err) {
      if (err instanceof ApiError && err.code === 'email_code_cooldown') {
        setWait(60)
        setInfo('Код уже отправлен. Проверьте почту, в том числе папку «Спам».')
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
        <h1>E-mail подтверждён</h1>
        <p className="sub" role="status">Адрес {user.email} подтверждён. Теперь мы можем присылать вам письма о заказах.</p>
        <Button full onClick={() => nav(homeFor(user.type), { replace: true })}>Продолжить</Button>
      </section>
    )
  }

  if (!user.email) {
    return (
      <section className="auth">
        <h1>Подтверждение e-mail</h1>
        <p className="sub">В вашем профиле не указан e-mail. Добавьте его в личном кабинете, и мы пришлём код.</p>
        <div className="links"><Link to="/account">Личный кабинет</Link></div>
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
      <h1>Подтвердите e-mail</h1>
      <p className="sub">Введите 6-значный код из письма, которое мы отправили на {user.email}.</p>
      <form onSubmit={submit} noValidate>
        <CodeInput label="Код из письма" value={code} onChange={setCode} autoFocus />
        {info && <p role="status" className="form-info">{info}</p>}
        {error && <p role="alert" className="form-error">{error}</p>}
        <Button type="submit" full disabled={busy || code.length !== 6}>Подтвердить</Button>
      </form>
      <div className="links">
        <button type="button" className="link-btn" disabled={wait > 0} onClick={() => void send()}>
          {wait > 0 ? `Отправить код снова через ${wait} с` : 'Отправить код снова'}
        </button>
        <Link to={homeFor(user.type)}>Позже</Link>
      </div>
    </section>
  )
}
