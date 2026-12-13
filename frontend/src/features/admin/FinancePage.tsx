import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { dushanbeDate } from '@/features/courier/courierApi'
import { Button } from '@/shared/ui/Button'
import { Empty } from '@/shared/ui/Empty'
import { money } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { opsApi } from './opsApi'
import { formatValue } from './ReportsPage'
import { FormError, QueryState } from './ui'

/** Выплаты курьерам и (для супер-админа) финансовый отчёт за период. */
export function FinancePage() {
  const { t } = useI18n()
  const { user, can } = useAuth()
  const isSuper = user?.type === 'SuperAdmin'
  const [from, setFrom] = useState(() => dushanbeDate(-29))
  const [to, setTo] = useState(() => dushanbeDate())
  const valid = !!from && !!to && from <= to
  const payouts = useQuery({ queryKey: ['adm-payouts', from, to], queryFn: () => opsApi.payouts(from, to), enabled: valid && can('couriers.payouts'), retry: false })
  const finance = useQuery({ queryKey: ['adm-finance', from, to], queryFn: () => opsApi.finance(from, to), enabled: valid && isSuper, retry: false })
  const excel = useMutation({ mutationFn: (what: 'payouts' | 'finance') => (what === 'payouts' ? opsApi.exportPayouts(from, to) : opsApi.exportFinance(from, to)) })
  const p = payouts.data
  const f = finance.data

  return (
    <>
      <h1>{t('Финансы и выплаты')}</h1>
      <div className="adm-filters">
        <label className="adm-inline">{t('С')} <input type="date" aria-label={t('Начало периода')} value={from} onChange={(e) => setFrom(e.target.value)} /></label>
        <label className="adm-inline">{t('По')} <input type="date" aria-label={t('Конец периода')} value={to} onChange={(e) => setTo(e.target.value)} /></label>
      </div>
      {!valid && <FormError text={t('Конец периода раньше начала.')} />}
      {excel.isError && <FormError text={messageOf(excel.error)} />}

      {valid && can('couriers.payouts') && (
        <section className="adm-list" aria-label={t('Выплаты курьерам')}>
          <div className="adm-head"><h2>{t('Выплаты курьерам')}</h2><Button variant="secondary" disabled={excel.isPending} onClick={() => excel.mutate('payouts')}>{t('Скачать Excel')}</Button></div>
          <QueryState q={payouts} />
          {p && (!p.couriers?.length ? <Empty icon="money">{t('Нет данных за период.')}</Empty> : (
            <div className="adm-table-wrap">
              <table className="adm-table">
                <thead><tr><th>{t('Курьер')}</th><th>{t('Доставлено')}</th><th>{t('Не доставлено')}</th><th>{t('Заработок')}</th><th>{t('Наличные к сдаче')}</th></tr></thead>
                <tbody>
                  {p.couriers.map((c) => <tr key={c.courierId}><td>{c.name}<div className="adm-muted">{c.phone}</div></td><td>{c.delivered}</td><td>{c.failed}</td><td>{money(c.earnings)}</td><td>{money(c.cashToHandOver)}</td></tr>)}
                  <tr><th colSpan={3}>{t('Итого')}</th><th>{money(p.totalEarnings)}</th><th></th></tr>
                </tbody>
              </table>
            </div>
          ))}
        </section>
      )}

      {valid && isSuper && (
        <section className="adm-list" aria-label={t('Финансовый отчёт')}>
          <div className="adm-head"><h2>{t('Финансовый отчёт')}</h2><Button variant="secondary" disabled={excel.isPending} onClick={() => excel.mutate('finance')}>{t('Скачать Excel')}</Button></div>
          <QueryState q={finance} />
          {f?.summary && (
            <>
              <div className="adm-cards">{f.summary.map((m) => <div key={m.key} className="adm-stat"><span className="adm-stat-l">{m.title}</span><strong>{formatValue(m.value, m.type)}</strong></div>)}</div>
              {f.tables.filter((x) => x.rows.length > 0).map((table) => (
                <div key={table.key}>
                  <h3>{table.title}</h3>
                  <div className="adm-table-wrap">
                    <table className="adm-table">
                      <thead><tr>{table.columns.map((c) => <th key={c.key}>{c.title}</th>)}</tr></thead>
                      <tbody>{table.rows.map((row, i) => <tr key={i}>{table.columns.map((c) => <td key={c.key}>{formatValue(row[c.key], c.type)}</td>)}</tr>)}</tbody>
                    </table>
                  </div>
                </div>
              ))}
            </>
          )}
        </section>
      )}
    </>
  )
}
