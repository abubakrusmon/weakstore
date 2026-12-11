import { useState, type FormEvent } from 'react'
import { useMutation } from '@tanstack/react-query'
import { ApiError } from '@/shared/api/client'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { productApi } from './productApi'
import { useI18n } from '@/shared/i18n/I18n'

export function NotifyForm({ variantId }: { variantId: string }) {
  const { t } = useI18n()
  const [email, setEmail] = useState('')
  const m = useMutation({ mutationFn: () => productApi.notify(variantId, email.trim()) })
  const submit = (e: FormEvent) => { e.preventDefault(); if (email.trim()) m.mutate() }

  if (m.isSuccess) return <p className="notify-ok" role="status">{t('Готово! Напишем на {e}, как только товар появится.', { e: email.trim() })}</p>
  return (
    <form className="notify" onSubmit={submit} noValidate>
      <p className="notify-t">{t('Нет в наличии. Сообщить о поступлении?')}</p>
      <div className="notify-row">
        <Input type="email" label={t('Email для уведомления')} placeholder="you@example.com" value={email} onChange={(e) => setEmail(e.target.value)} />
        <Button type="submit" disabled={m.isPending}>{t('Сообщить мне')}</Button>
      </div>
      {m.isError && <p className="notify-err" role="alert">{m.error instanceof ApiError ? m.error.message : t('Не удалось подписаться')}</p>}
    </form>
  )
}
