import { useState, type FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import { LangMenu } from '@/app/LangMenu'
import { ApiError, refreshSession, sessionExpired } from '@/shared/api/client'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { useAuth } from './AuthContext'
import { authApi } from './authApi'
import { messageOf } from './errors'
import { homeFor } from './roles'
import './auth.css'

const MIN_LENGTH = 8

/** Отправляет смену пароля; если access-токен успел истечь, обновляет его и повторяет. */
async function send(current: string, next: string) {
  try { await authApi.changePassword(current, next) }
  catch (e) {
    if (!(e instanceof ApiError) || e.status !== 401) throw e
    if (!(await refreshSession())) { sessionExpired(); throw e }
    await authApi.changePassword(current, next)
  }
}

export function ChangePasswordPage() {
  const { t } = useI18n()
  const { user, mustChangePassword, reload, logout } = useAuth()
  const nav = useNavigate()
  const qc = useQueryClient()
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [repeat, setRepeat] = useState('')
  const [problem, setProblem] = useState('')
  const home = user ? homeFor(user.type) : '/'

  const explain = (e: unknown) => {
    const code = e instanceof ApiError ? e.code : undefined
    if (code === 'bad_old_password') return t('Текущий пароль указан неверно.')
    if (code === 'password_unchanged') return t('Новый пароль должен отличаться от текущего.')
    if (code === 'too_many_requests') return t('Слишком много попыток. Повторите через минуту.')
    return messageOf(e)
  }

  const change = useMutation({
    mutationFn: async () => {
      await send(current, next)
      // Новый access-токен и свежие данные пользователя: флаг временного пароля снят.
      await refreshSession()
      await reload()
    },
    onSuccess: () => {
      // Ответы «403», накопленные до смены, больше не нужны.
      qc.removeQueries()
      nav(home, { replace: true })
    },
    onError: (e) => setProblem(explain(e)),
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    const bad = !current ? t('Введите текущий пароль.')
      : next.length < MIN_LENGTH ? t('Новый пароль — не короче {n} символов.', { n: MIN_LENGTH })
        : next !== repeat ? t('Пароли не совпадают.')
          : ''
    setProblem(bad)
    if (!bad) change.mutate()
  }

  const leave = async () => {
    // Даже если сервер не ответил, на этом устройстве выход уже выполнен.
    try { await logout() } catch { /* сессия очищена */ }
    nav('/login', { replace: true })
  }

  return (
    <main className="auth">
      <div className="auth-lang"><LangMenu /></div>
      <h1>{t('Смена пароля')}</h1>
      <p className="sub">
        {mustChangePassword
          ? t('У вас временный пароль. Задайте свой, чтобы продолжить работу.')
          : t('Остальные устройства после смены пароля выйдут из аккаунта.')}
      </p>
      <form onSubmit={submit} noValidate aria-label={t('Смена пароля')}>
        <Input label={mustChangePassword ? t('Текущий (временный) пароль') : t('Текущий пароль')} type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} />
        <Input label={t('Новый пароль')} type="password" autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)} />
        <Input label={t('Повторите пароль')} type="password" autoComplete="new-password" value={repeat} onChange={(e) => setRepeat(e.target.value)} />
        <p className="form-info">{t('Не короче {n} символов и не такой, как текущий.', { n: MIN_LENGTH })}</p>
        {problem && <p role="alert" className="form-error">{problem}</p>}
        <Button type="submit" full aria-busy={change.isPending} disabled={change.isPending}>{t('Сменить пароль')}</Button>
      </form>
      <div className="links">
        {mustChangePassword ? <span /> : <Link to={home}>{t('Назад')}</Link>}
        <button type="button" className="link-btn" onClick={() => void leave()}>{t('Выйти')}</button>
      </div>
    </main>
  )
}
