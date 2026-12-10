import { useState, type FormEvent } from 'react'
import { useMutation } from '@tanstack/react-query'
import { ApiError } from '@/shared/api/client'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { productApi } from './productApi'

export function NotifyForm({ variantId }: { variantId: string }) {
  const [email, setEmail] = useState('')
  const m = useMutation({ mutationFn: () => productApi.notify(variantId, email.trim()) })
  const submit = (e: FormEvent) => { e.preventDefault(); if (email.trim()) m.mutate() }

  if (m.isSuccess) return <p className="notify-ok" role="status">Готово! Напишем на {email.trim()}, как только товар появится.</p>
  return (
    <form className="notify" onSubmit={submit} noValidate>
      <p className="notify-t">Нет в наличии. Сообщить о поступлении?</p>
      <div className="notify-row">
        <Input type="email" label="Email для уведомления" placeholder="you@example.com" value={email} onChange={(e) => setEmail(e.target.value)} />
        <Button type="submit" disabled={m.isPending}>Сообщить мне</Button>
      </div>
      {m.isError && <p className="notify-err" role="alert">{m.error instanceof ApiError ? m.error.message : 'Не удалось подписаться'}</p>}
    </form>
  )
}
