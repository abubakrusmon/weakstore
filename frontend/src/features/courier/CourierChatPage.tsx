import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { messageOf } from '@/features/auth/errors'
import { courierApi, dushanbeTime } from './courierApi'
import { LoadError, Loading } from './CourierUi'
import { useI18n } from '@/shared/i18n/I18n'
import { Empty } from '@/shared/ui/Empty'

// Живые события ускоряют обновление, опрос остаётся запасным вариантом.
const POLL_MS = 10_000

export function CourierChatPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [text, setText] = useState('')
  const end = useRef<HTMLDivElement>(null)
  const q = useQuery({ queryKey: ['courier', 'chat'], queryFn: courierApi.chat, refetchInterval: POLL_MS, staleTime: 0 })
  const send = useMutation({
    mutationFn: courierApi.sendChat,
    networkMode: 'always',
    onSuccess: () => { setText(''); void qc.invalidateQueries({ queryKey: ['courier', 'chat'] }) },
  })
  const last = q.data?.[q.data.length - 1]?.id

  useEffect(() => { end.current?.scrollIntoView?.({ block: 'end' }) }, [last])

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (text.trim() && !send.isPending) send.mutate(text.trim())
  }

  return (
    <>
      <h1 className="cr-h">{t('Чат с диспетчером')}</h1>
      {q.isError && <LoadError error={q.error} onRetry={() => void q.refetch()} />}
      {q.isLoading && <Loading />}
      {q.data && (q.data.length === 0 ? <Empty icon="chat">{t('Сообщений пока нет.')}</Empty> : (
        <ul className="cr-chat" aria-label={t('Сообщения')} aria-live="polite">
          {q.data.map((m) => (
            <li key={m.id} className={m.fromStaff ? 'in' : 'out'}>
              <b>{m.fromStaff ? m.senderName ?? t('Диспетчер') : t('Вы')}</b>
              <span>{m.text}</span>
              <time dateTime={m.createdAt}>{dushanbeTime(m.createdAt)}</time>
            </li>
          ))}
        </ul>
      ))}
      <form className="cr-send" onSubmit={submit}>
        <textarea className="cr-text" rows={2} maxLength={2000} aria-label={t('Сообщение диспетчеру')} placeholder={t('Сообщение…')} value={text} onChange={(e) => setText(e.target.value)} />
        {send.isError && <p className="cr-err" role="alert">{messageOf(send.error)}</p>}
        <Button type="submit" full aria-busy={send.isPending} disabled={!text.trim() || send.isPending}>{t('Отправить')}</Button>
      </form>
      <div ref={end} />
    </>
  )
}
