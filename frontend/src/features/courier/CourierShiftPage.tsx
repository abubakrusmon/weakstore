import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { money } from '@/shared/lib/format'
import { messageOf } from '@/features/auth/errors'
import { courierApi, stateLabel, transportLabel, type Shift, type Transport } from './courierApi'
import { CourierSchedule } from './CourierSchedule'
import { LoadError, Loading } from './CourierUi'
import { useI18n } from '@/shared/i18n/I18n'

const time = (iso: string | null) => (iso ? new Date(iso).toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit' }) : '')

export function CourierShiftPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [transport, setTransport] = useState<Transport>('Bicycle')
  const [error, setError] = useState('')
  const q = useQuery({ queryKey: ['courier', 'shift'], queryFn: courierApi.shift })
  const ok = (s: Shift) => { setError(''); qc.setQueryData(['courier', 'shift'], s); void qc.invalidateQueries({ queryKey: ['courier', 'orders'] }) }
  const m = useMutation({ mutationFn: (fn: () => Promise<Shift>) => fn(), networkMode: 'always', onSuccess: ok, onError: (e) => setError(messageOf(e)) })
  const go = (fn: () => Promise<Shift>) => { setError(''); m.mutate(fn) }

  if (!q.data) return q.isLoading ? <Loading /> : <LoadError error={q.error} onRetry={() => void q.refetch()} />
  const s = q.data
  const off = s.status === 'OffShift'

  return (
    <>
      <h1 className="cr-h">{t('Смена')}</h1>
      <section className="cr-box">
        <p className="cr-big">{t(stateLabel[s.status])}</p>
        {!off && <p className="cr-muted">{t('Начата в {time}', { time: time(s.startedAt) })}{s.transport ? ` · ${t(transportLabel[s.transport])}` : ''}</p>}
        <p className="cr-muted">{t('Пока вы на смене, приложение раз в минуту отправляет вашу геопозицию. Вне смены она не передаётся.')}</p>
      </section>

      {off ? (
        <section className="cr-box">
          <h2>{t('На чём работаете сегодня?')}</h2>
          <div className="cr-tabs" role="radiogroup" aria-label={t('Транспорт')}>
            {(Object.keys(transportLabel) as Transport[]).map((x) => (
              <button key={x} type="button" role="radio" aria-checked={transport === x} className={'cr-seg' + (transport === x ? ' on' : '')} onClick={() => setTransport(x)}>{t(transportLabel[x])}</button>
            ))}
          </div>
          <Button full aria-busy={m.isPending} disabled={m.isPending} onClick={() => go(() => courierApi.start(transport))}>{t('Начать смену')}</Button>
        </section>
      ) : (
        <section className="cr-box">
          <div className="cr-row">
            {s.status === 'Break'
              ? <Button disabled={m.isPending} onClick={() => go(() => courierApi.setBreak(false))}>{t('Вернуться с перерыва')}</Button>
              : <Button variant="secondary" disabled={m.isPending} onClick={() => go(() => courierApi.setBreak(true))}>{t('Перерыв')}</Button>}
            <Button variant="secondary" disabled={m.isPending} onClick={() => go(() => courierApi.end())}>{t('Завершить смену')}</Button>
          </div>
        </section>
      )}

      {error && <p className="cr-err" role="alert">{error}</p>}

      <section className="cr-box" aria-label={t('Деньги за смену')}>
        <h2>{t('Деньги за смену')}</h2>
        <dl className="cr-kv">
          <div><dt>{t('Наличные')}</dt><dd>{money(s.cashCollected)}</dd></div>
          <div><dt>{t('Картой')}</dt><dd>{money(s.cardCollected)}</dd></div>
          <div className="strong"><dt>{t('Сдать в кассу')}</dt><dd>{money(s.cashToHandOver)}</dd></div>
        </dl>
        <p className="cr-muted">{t('Сдачу наличных подтверждает администратор.')}</p>
      </section>

      <CourierSchedule />
    </>
  )
}
