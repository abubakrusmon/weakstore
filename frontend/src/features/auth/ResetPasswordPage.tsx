import { useEffect, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Button } from '@/shared/ui/Button'
import { CodeInput } from '@/shared/ui/CodeInput'
import { Input } from '@/shared/ui/Input'
import { authApi } from './authApi'
import { ApiError } from '@/shared/api/client'
import { messageOf } from './errors'
import './auth.css'
import { useI18n } from '@/shared/i18n/I18n'

export function ResetPasswordPage() {
  const { t } = useI18n()
  const email = useSearchParams()[0].get('email') ?? ''
  const [code, setCode] = useState('')
  // Поля нового пароля появляются только после того, как сервер принял код.
  const [verified, setVerified] = useState(false)
  const [pw, setPw] = useState('')
  const [rep, setRep] = useState('')
  const [done, setDone] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [info, setInfo] = useState('')
  const [wait, setWait] = useState(60)

  useEffect(() => {
    if (wait <= 0) return
    const t = setTimeout(() => setWait((w) => w - 1), 1000)
    return () => clearTimeout(t)
  }, [wait])

  const resend = async () => {
    setError(''); setInfo('')
    try { await authApi.forgot(email); setWait(60); setInfo(t('Новый код отправлен.')) } catch (err) { setError(messageOf(err)) }
  }

  const check = async (e: FormEvent) => {
    e.preventDefault()
    if (code.length !== 6) return setError(t('Введите 6-значный код из письма'))
    setBusy(true); setError(''); setInfo('')
    try { await authApi.verifyResetCode(email, code); setVerified(true) } catch (err) { setError(messageOf(err)) } finally { setBusy(false) }
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (pw.length < 8) return setError(t('Пароль — минимум 8 символов'))
    if (pw !== rep) return setError(t('Пароли не совпадают'))
    setBusy(true); setError('')
    try { await authApi.reset(email, code, pw); setDone(true) } catch (err) {
      setError(messageOf(err))
      // Код успел истечь — возвращаемся к его вводу.
      if (err instanceof ApiError && err.code === 'reset_invalid') { setVerified(false); setCode('') }
    } finally { setBusy(false) }
  }

  if (!email) return <section className="auth"><h1>{t('Нужен e-mail')}</h1><div className="links"><Link to="/forgot-password">{t('Запросить код')}</Link></div></section>

  return (
    <section className="auth">
      <h1>{t('Новый пароль')}</h1>
      {done ? (
        <><p className="notice" role="status">{t('Пароль изменён.')}</p><div className="links"><Link to="/login">{t('Войти')}</Link></div></>
      ) : verified ? (
        <>
          <p className="sub" role="status">{t('Код принят. Задайте новый пароль.')}</p>
          <form onSubmit={submit} noValidate>
            <Input label={t('Новый пароль')} type="password" autoComplete="new-password" autoFocus value={pw} onChange={(e) => setPw(e.target.value)} required />
            <Input label={t('Повторите пароль')} type="password" autoComplete="new-password" value={rep} onChange={(e) => setRep(e.target.value)} required />
            {error && <p role="alert" className="form-error">{error}</p>}
            <Button type="submit" full disabled={busy}>{t('Сохранить')}</Button>
          </form>
          <div className="links"><Link to="/login">{t('Ко входу')}</Link></div>
        </>
      ) : (
        <>
          <p className="sub">Мы отправили 6-значный код на {email}. Введите его — после проверки можно будет задать новый пароль.</p>
          <form onSubmit={check} noValidate>
            <CodeInput label={t('Код из письма')} value={code} onChange={setCode} autoFocus />
            {info && <p role="status" className="form-info">{info}</p>}
            {error && <p role="alert" className="form-error">{error}</p>}
            <Button type="submit" full disabled={busy}>{t('Проверить код')}</Button>
          </form>
          <div className="links">
            <button type="button" className="link-btn" disabled={wait > 0} onClick={() => void resend()}>
              {wait > 0 ? t('Отправить код снова через {n} с', { n: wait }) : t('Отправить код снова')}
            </button>
            <Link to="/login">{t('Ко входу')}</Link>
          </div>
        </>
      )}
    </section>
  )
}
