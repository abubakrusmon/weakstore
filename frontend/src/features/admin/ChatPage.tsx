import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useSearchParams } from 'react-router-dom'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { dateTime } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { adminApi } from './adminApi'
import { courierAdminApi } from './courierAdminApi'
import { Choice, FormError, QueryState } from './ui'
import { Empty } from '@/shared/ui/Empty'

/** Опрос — запасной вариант, если живое соединение недоступно. */
const POLL_MS = 15_000

function Thread({ courierId, name }: { courierId: string; name: string }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [text, setText] = useState('')
  const end = useRef<HTMLDivElement>(null)
  const q = useQuery({
    queryKey: ['adm-chat', courierId],
    queryFn: async () => {
      const messages = await courierAdminApi.chat(courierId)
      // Сервер отметил входящие прочитанными — обновляем счётчики в списке.
      void qc.invalidateQueries({ queryKey: ['adm-chats'] })
      return messages
    },
    refetchInterval: POLL_MS, retry: false,
  })
  const send = useMutation({
    mutationFn: (v: string) => courierAdminApi.send(courierId, v),
    onSuccess: () => { setText(''); void qc.invalidateQueries({ queryKey: ['adm-chat', courierId] }) },
  })
  const count = q.data?.length ?? 0
  useEffect(() => { end.current?.scrollIntoView?.({ block: 'nearest' }) }, [count])
  const submit = (e: FormEvent) => { e.preventDefault(); if (text.trim()) send.mutate(text.trim()) }
  return (
    <section className="adm-panel" aria-label={t('Переписка: {name}', { name })}>
      <h2>{name}</h2>
      <QueryState q={q} />
      <div className="adm-chat" role="log" aria-live="polite">
        {q.data?.length === 0 && <Empty icon="chat">{t('Сообщений пока нет.')}</Empty>}
        {q.data?.map((m) => (
          <div key={m.id} className={'adm-msg' + (m.fromStaff ? ' mine' : '')}>
            <p>{m.text}</p>
            <small>{m.senderName ? `${m.senderName} · ` : ''}{dateTime(m.createdAt)}</small>
          </div>
        ))}
        <div ref={end} />
      </div>
      <form className="adm-chat-form" onSubmit={submit}>
        <textarea aria-label={t('Сообщение курьеру')} rows={2} maxLength={1000} value={text} onChange={(e) => setText(e.target.value)} />
        <Button type="submit" aria-busy={send.isPending} disabled={send.isPending || !text.trim()}>{t('Отправить')}</Button>
      </form>
      <FormError text={send.isError ? messageOf(send.error) : ''} />
    </section>
  )
}

export function ChatPage() {
  const { t } = useI18n()
  const [params, setParams] = useSearchParams()
  const courierId = params.get('courier') ?? ''
  const q = useQuery({ queryKey: ['adm-chats'], queryFn: courierAdminApi.conversations, refetchInterval: POLL_MS, retry: false })
  const couriers = useQuery({ queryKey: ['adm-couriers'], queryFn: adminApi.couriers, retry: false })
  const open = (id: string) => setParams(id ? { courier: id } : {})
  const name = q.data?.find((c) => c.courierId === courierId)?.courierName ?? couriers.data?.find((c) => c.id === courierId)?.name ?? t('Курьер')
  return (
    <>
      <h1>{t('Чат с курьерами')}</h1>
      <div className="adm-two">
        <section className="adm-panel" aria-label={t('Диалоги')}>
          <h2>{t('Диалоги')}</h2>
          {couriers.data && (
            <Choice label={t('Написать курьеру')} value="" onChange={open}>
              <option value="">{t('Выберите курьера')}</option>
              {couriers.data.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
            </Choice>
          )}
          <QueryState q={q} />
          {q.data?.length === 0 && <Empty icon="chat">{t('Переписки пока нет.')}</Empty>}
          <ul className="adm-rows">
            {q.data?.map((c) => (
              <li key={c.courierId}>
                <span><strong>{c.courierName}</strong><div className="adm-muted">{c.lastFromStaff ? `${t('Вы:')} ` : ''}{c.lastText}</div></span>
                <span className="adm-inline">
                  {c.unread > 0 && <span className="pill warn">{c.unread}</span>}
                  <button type="button" className="adm-linkbtn" aria-label={`${t('Открыть')}: ${c.courierName}`} aria-pressed={c.courierId === courierId} onClick={() => open(c.courierId)}>{t('Открыть')}</button>
                </span>
              </li>
            ))}
          </ul>
        </section>
        {courierId && <Thread key={courierId} courierId={courierId} name={name} />}
      </div>
    </>
  )
}
