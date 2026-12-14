import { useQuery } from '@tanstack/react-query'
import { courierApi, dushanbeDate, hhmm } from './courierApi'
import { LoadError, Loading } from './CourierUi'
import { useI18n } from '@/shared/i18n/I18n'
import { store } from '@/shared/config/store'

const DAYS = 14

// Дата и время графика уже местные, поэтому форматируем их без сдвига пояса.
const dayLabel = (date: string) =>
  new Date(date + 'T00:00:00Z').toLocaleDateString('ru-RU', { weekday: 'short', day: 'numeric', month: 'short', timeZone: 'UTC' })

export function CourierSchedule() {
  const { t } = useI18n()
  const from = dushanbeDate(0), to = dushanbeDate(DAYS - 1)
  const q = useQuery({ queryKey: ['courier', 'schedule', from, to], queryFn: () => courierApi.schedule(from, to) })

  return (
    <section className="cr-box" aria-label={t('График')}>
      <h2>{t('График на 14 дней')}</h2>
      {q.isLoading && <Loading />}
      {q.isError && <LoadError error={q.error} onRetry={() => void q.refetch()} />}
      {q.data && (
        <>
          <dl className="cr-kv">
            {Array.from({ length: DAYS }, (_, i) => dushanbeDate(i)).map((date) => {
              const entries = q.data.filter((e) => e.date === date)
              return (
                <div key={date}>
                  <dt>{dayLabel(date)}</dt>
                  <dd className={entries.length ? undefined : 'off'}>
                    {entries.length
                      ? entries.map((e) => <span key={e.id}>{hhmm(e.from)}–{hhmm(e.to)}{e.zoneName && <small>{e.zoneName}</small>}{e.note && <small>{e.note}</small>}</span>)
                      : t('нет смены')}
                  </dd>
                </div>
              )
            })}
          </dl>
          <p className="cr-muted">{t('Время местное ({city}).', { city: store.city })}</p>
        </>
      )}
    </section>
  )
}
