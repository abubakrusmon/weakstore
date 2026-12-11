import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { dushanbeDate } from '@/features/courier/courierApi'
import { Button } from '@/shared/ui/Button'
import { money } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { REPORT_TABS, reportsApi, type ValueType } from './reportsApi'
import { FormError, QueryState } from './ui'
import { Empty } from '@/shared/ui/Empty'

const number = new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 2 })

export function formatValue(value: unknown, type: ValueType): string {
  if (value === null || value === undefined || value === '') return '—'
  if (type === 'money') return money(Number(value))
  if (type === 'number') return number.format(Number(value))
  if (type === 'percent') return `${number.format(Number(value))} %`
  if (type === 'date') {
    const text = String(value)
    // «2026-12-01» показываем как есть по календарю, без сдвига часовым поясом.
    const d = new Date(text.length === 10 ? `${text}T00:00:00` : text)
    return Number.isNaN(d.getTime()) ? text : d.toLocaleDateString('ru-RU')
  }
  return String(value)
}

export function ReportsPage() {
  const { t } = useI18n()
  const { can } = useAuth()
  const tabs = REPORT_TABS.filter((x) => can(x.perm))
  const [type, setType] = useState<string>(tabs[0]?.type ?? '')
  const [days, setDays] = useState<number | null>(30)
  const [custom, setCustom] = useState({ from: dushanbeDate(-29), to: dushanbeDate() })
  const from = days ? dushanbeDate(1 - days) : custom.from
  const to = days ? dushanbeDate() : custom.to
  const valid = !!from && !!to && from <= to
  const q = useQuery({ queryKey: ['adm-report', type, from, to], queryFn: () => reportsApi.get(type, from, to), enabled: !!type && valid, retry: false })
  const excel = useMutation({ mutationFn: () => reportsApi.export(type, from, to) })

  if (tabs.length === 0) return <><h1>{t('Отчёты')}</h1><Empty icon="chart">{t('Нет доступных отчётов.')}</Empty></>

  return (
    <>
      <div className="adm-head">
        <h1>{t('Отчёты')}</h1>
        {can('reports.export') && <Button aria-busy={excel.isPending} disabled={!valid || excel.isPending} onClick={() => excel.mutate()}>{t('Скачать Excel')}</Button>}
      </div>
      <div className="adm-seg" role="group" aria-label={t('Вид отчёта')}>
        {tabs.map((x) => (
          <button key={x.type} type="button" className={x.type === type ? 'on' : ''} aria-pressed={x.type === type}
            onClick={() => { setType(x.type); excel.reset() }}>{t(x.title)}</button>
        ))}
      </div>
      <div className="adm-filters">
        <div className="adm-seg" role="group" aria-label={t('Период')}>
          {[7, 30, 90].map((n) => (
            <button key={n} type="button" className={days === n ? 'on' : ''} aria-pressed={days === n} onClick={() => setDays(n)}>{t('{n} дней', { n })}</button>
          ))}
          <button type="button" className={days === null ? 'on' : ''} aria-pressed={days === null}
            onClick={() => { setCustom({ from, to }); setDays(null) }}>{t('Свои даты')}</button>
        </div>
        {days === null && (
          <>
            <label className="adm-inline">{t('С')} <input type="date" aria-label={t('Начало периода')} value={custom.from} onChange={(e) => setCustom({ ...custom, from: e.target.value })} /></label>
            <label className="adm-inline">{t('По')} <input type="date" aria-label={t('Конец периода')} value={custom.to} onChange={(e) => setCustom({ ...custom, to: e.target.value })} /></label>
          </>
        )}
      </div>
      {!valid && <FormError text={t('Конец периода раньше начала.')} />}
      {excel.isError && <FormError text={messageOf(excel.error)} />}
      {valid && <QueryState q={q} />}
      {valid && q.data && (
        <>
          <div className="adm-cards">
            {q.data.summary.map((m) => (
              <div key={m.key} className="adm-stat"><span className="adm-stat-l">{m.title}</span><strong>{formatValue(m.value, m.type)}</strong></div>
            ))}
          </div>
          {q.data.tables.map((table) => (
            <section key={table.key} className="adm-list" aria-label={table.title}>
              <h2>{table.title}</h2>
              {table.rows.length === 0 ? <Empty icon="chart">{t('Нет данных за период.')}</Empty> : (
                <div className="adm-table-wrap">
                  <table className="adm-table">
                    <thead><tr>{table.columns.map((c) => <th key={c.key}>{c.title}</th>)}</tr></thead>
                    <tbody>
                      {table.rows.map((row, i) => <tr key={i}>{table.columns.map((c) => <td key={c.key}>{formatValue(row[c.key], c.type)}</td>)}</tr>)}
                    </tbody>
                  </table>
                </div>
              )}
            </section>
          ))}
        </>
      )}
    </>
  )
}
