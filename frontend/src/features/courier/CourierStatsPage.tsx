import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { money } from '@/shared/lib/format'
import { courierApi, dushanbeDate, durationLabel } from './courierApi'
import { LoadError, Loading } from './CourierUi'
import { useI18n } from '@/shared/i18n/I18n'

const periods = [
  { id: 'today', label: 'Сегодня', days: 0 },
  { id: 'week', label: '7 дней', days: -6 },
  { id: 'month', label: '30 дней', days: -29 },
] as const

export function CourierStatsPage() {
  const { t } = useI18n()
  const [p, setP] = useState<(typeof periods)[number]['id']>('today')
  const days = periods.find((x) => x.id === p)!.days
  const from = dushanbeDate(days), to = dushanbeDate(0)
  const q = useQuery({ queryKey: ['courier', 'stats', from, to], queryFn: () => courierApi.stats(from, to) })
  const s = q.data

  return (
    <>
      <h1 className="cr-h">{t('Итоги')}</h1>
      <div className="cr-tabs" role="tablist" aria-label={t('Период')}>
        {periods.map((x) => <button key={x.id} type="button" role="tab" aria-selected={p === x.id} className={'cr-seg' + (p === x.id ? ' on' : '')} onClick={() => setP(x.id)}>{t(x.label)}</button>)}
      </div>
      {q.isLoading && <Loading />}
      {q.isError && <LoadError error={q.error} onRetry={() => void q.refetch()} />}
      {s && (
        <>
          <div className="cr-grid">
            <div className="cr-stat"><span>{t('Доставлено')}</span><b>{s.delivered}</b></div>
            <div className="cr-stat"><span>{t('Не доставлено')}</span><b>{s.failed}</b></div>
            <div className="cr-stat accent"><span>{t('Заработок')}</span><b>{money(s.earnings)}</b></div>
            <div className="cr-stat"><span>{t('Рейтинг')}</span><b>{s.rating != null ? s.rating.toFixed(1).replace('.', ',') : '—'}</b></div>
          </div>
          <section className="cr-box">
            <h2>{t('Деньги')}</h2>
            <dl className="cr-kv">
              <div><dt>{t('Принято наличными')}</dt><dd>{money(s.cashCollected)}</dd></div>
              <div><dt>{t('Принято картой')}</dt><dd>{money(s.cardCollected)}</dd></div>
              <div><dt>{t('Сдано в кассу')}</dt><dd>{money(s.cashHandedOver)}</dd></div>
              <div className="strong"><dt>{t('Осталось сдать')}</dt><dd>{money(s.cashToHandOver)}</dd></div>
            </dl>
          </section>
          <section className="cr-box">
            <h2>{t('Время')}</h2>
            <dl className="cr-kv">
              <div><dt>{t('Смен')}</dt><dd>{s.shifts}</dd></div>
              <div><dt>{t('На линии')}</dt><dd>{durationLabel(s.minutesOnShift, t)}</dd></div>
            </dl>
          </section>
        </>
      )}
    </>
  )
}
