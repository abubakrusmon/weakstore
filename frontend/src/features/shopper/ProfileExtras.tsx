import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { shopperApi } from './shopperApi'

/** Согласие на рассылки и удаление аккаунта. */
export function ProfileExtras() {
  const { t } = useI18n()
  const { logout } = useAuth()
  const qc = useQueryClient()
  const settings = useQuery({ queryKey: ['notification-settings'], queryFn: shopperApi.notificationSettings, retry: false })
  const consent = useMutation({ mutationFn: shopperApi.setNotificationSettings, onSuccess: (s) => qc.setQueryData(['notification-settings'], s) })
  const [open, setOpen] = useState(false)
  const [password, setPassword] = useState('')
  const remove = useMutation({ mutationFn: () => shopperApi.deleteAccount(password), onSuccess: async () => { await logout().catch(() => undefined); qc.clear() } })
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (window.confirm(t('Удалить аккаунт без возможности восстановления?'))) remove.mutate()
  }
  return (
    <>
      <section className="acc-form">
        <h2>{t('Уведомления')}</h2>
        <label className="co-choice">
          <input type="checkbox" checked={!!settings.data?.marketingConsent} disabled={!settings.data || consent.isPending}
            onChange={(e) => consent.mutate(e.target.checked)} /> {t('Присылать акции и напоминания')}
        </label>
        {consent.isError && <p role="alert" className="form-error">{messageOf(consent.error)}</p>}
      </section>

      <form className="acc-form" onSubmit={submit} noValidate aria-label={t('Удаление аккаунта')}>
        <h2>{t('Удаление аккаунта')}</h2>
        <p className="co-note">{t('Профиль, адреса и избранное будут удалены. Пока есть незавершённые заказы, удалить аккаунт нельзя.')}</p>
        {!open ? <Button variant="secondary" onClick={() => setOpen(true)}>{t('Удалить аккаунт')}</Button> : (
          <>
            <Input label={t('Пароль (если задан)')} type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="current-password" />
            {remove.isError && <p role="alert" className="form-error">{messageOf(remove.error)}</p>}
            <Button type="submit" disabled={remove.isPending}>{t('Удалить навсегда')}</Button>
          </>
        )}
      </form>
    </>
  )
}
