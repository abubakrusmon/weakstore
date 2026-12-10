import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { money } from '@/shared/lib/format'
import { messageOf } from '@/features/auth/errors'
import { courierApi, stateLabel, transportLabel, type Shift, type Transport } from './courierApi'

const time = (iso: string | null) => (iso ? new Date(iso).toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit' }) : '')

export function CourierShiftPage() {
  const qc = useQueryClient()
  const [transport, setTransport] = useState<Transport>('Bicycle')
  const [error, setError] = useState('')
  const q = useQuery({ queryKey: ['courier', 'shift'], queryFn: courierApi.shift })
  const ok = (s: Shift) => { setError(''); qc.setQueryData(['courier', 'shift'], s); void qc.invalidateQueries({ queryKey: ['courier', 'orders'] }) }
  const m = useMutation({ mutationFn: (fn: () => Promise<Shift>) => fn(), onSuccess: ok, onError: (e) => setError(messageOf(e)) })
  const go = (fn: () => Promise<Shift>) => { setError(''); m.mutate(fn) }

  if (q.isLoading) return <p className="cr-muted" role="status">Загрузка…</p>
  if (q.isError || !q.data) return <p className="cr-err" role="alert">{messageOf(q.error)}</p>
  const s = q.data
  const off = s.status === 'OffShift'

  return (
    <>
      <h1 className="cr-h">Смена</h1>
      <section className="cr-box">
        <p className="cr-big">{stateLabel[s.status]}</p>
        {!off && <p className="cr-muted">Начата в {time(s.startedAt)}{s.transport ? ` · ${transportLabel[s.transport]}` : ''}</p>}
        <p className="cr-muted">Пока вы на смене, приложение раз в минуту отправляет вашу геопозицию. Вне смены она не передаётся.</p>
      </section>

      {off ? (
        <section className="cr-box">
          <h2>На чём работаете сегодня?</h2>
          <div className="cr-tabs" role="radiogroup" aria-label="Транспорт">
            {(Object.keys(transportLabel) as Transport[]).map((t) => (
              <button key={t} type="button" role="radio" aria-checked={transport === t} className={'cr-seg' + (transport === t ? ' on' : '')} onClick={() => setTransport(t)}>{transportLabel[t]}</button>
            ))}
          </div>
          <Button full disabled={m.isPending} onClick={() => go(() => courierApi.start(transport))}>Начать смену</Button>
        </section>
      ) : (
        <section className="cr-box">
          <div className="cr-row">
            {s.status === 'Break'
              ? <Button disabled={m.isPending} onClick={() => go(() => courierApi.setBreak(false))}>Вернуться с перерыва</Button>
              : <Button variant="secondary" disabled={m.isPending} onClick={() => go(() => courierApi.setBreak(true))}>Перерыв</Button>}
            <Button variant="secondary" disabled={m.isPending} onClick={() => go(() => courierApi.end())}>Завершить смену</Button>
          </div>
        </section>
      )}

      {error && <p className="cr-err" role="alert">{error}</p>}

      <section className="cr-box" aria-label="Деньги за смену">
        <h2>Деньги за смену</h2>
        <dl className="cr-kv">
          <div><dt>Наличные</dt><dd>{money(s.cashCollected)}</dd></div>
          <div><dt>Картой</dt><dd>{money(s.cardCollected)}</dd></div>
          <div className="strong"><dt>Сдать в кассу</dt><dd>{money(s.cashToHandOver)}</dd></div>
        </dl>
        <p className="cr-muted">Сдачу наличных подтверждает администратор.</p>
      </section>
    </>
  )
}
