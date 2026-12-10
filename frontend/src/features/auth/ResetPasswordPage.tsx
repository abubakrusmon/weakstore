import { useEffect, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Button } from '@/shared/ui/Button'
import { CodeInput } from '@/shared/ui/CodeInput'
import { Input } from '@/shared/ui/Input'
import { authApi } from './authApi'
import { messageOf } from './errors'
import './auth.css'

export function ResetPasswordPage() {
  const email = useSearchParams()[0].get('email') ?? ''
  const [code, setCode] = useState('')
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
    try { await authApi.forgot(email); setWait(60); setInfo('Новый код отправлен.') } catch (err) { setError(messageOf(err)) }
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (code.length !== 6) return setError('Введите 6-значный код из письма')
    if (pw.length < 8) return setError('Пароль — минимум 8 символов')
    if (pw !== rep) return setError('Пароли не совпадают')
    setBusy(true); setError('')
    try { await authApi.reset(email, code, pw); setDone(true) } catch (err) { setError(messageOf(err)) } finally { setBusy(false) }
  }

  if (!email) return <section className="auth"><h1>Нужен e-mail</h1><div className="links"><Link to="/forgot-password">Запросить код</Link></div></section>

  return (
    <section className="auth">
      <h1>Новый пароль</h1>
      {done ? (
        <><p className="notice" role="status">Пароль изменён.</p><div className="links"><Link to="/login">Войти</Link></div></>
      ) : (
        <>
          <p className="sub">Мы отправили 6-значный код на {email}. Введите его и задайте новый пароль.</p>
          <form onSubmit={submit} noValidate>
            <CodeInput label="Код из письма" value={code} onChange={setCode} autoFocus />
            <Input label="Новый пароль" type="password" autoComplete="new-password" value={pw} onChange={(e) => setPw(e.target.value)} required />
            <Input label="Повторите пароль" type="password" autoComplete="new-password" value={rep} onChange={(e) => setRep(e.target.value)} required />
            {info && <p role="status" className="form-info">{info}</p>}
            {error && <p role="alert" className="form-error">{error}</p>}
            <Button type="submit" full disabled={busy}>Сохранить</Button>
          </form>
          <div className="links">
            <button type="button" className="link-btn" disabled={wait > 0} onClick={() => void resend()}>
              {wait > 0 ? `Отправить код снова через ${wait} с` : 'Отправить код снова'}
            </button>
            <Link to="/login">Ко входу</Link>
          </div>
        </>
      )}
    </section>
  )
}
