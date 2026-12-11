import { Select } from '@/shared/ui/Select'
import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { adminApi, type StockRow } from './adminApi'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'

function ReceiveCell({ r }: { r: StockRow }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const [qty, setQty] = useState('')
  const [err, setErr] = useState('')
  const m = useMutation({
    mutationFn: () => adminApi.receive(r.variantId, r.warehouseId, Number(qty), 'Приход через панель'),
    onSuccess: () => { setOpen(false); setQty(''); setErr(''); void qc.invalidateQueries({ queryKey: ['adm-stock'] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  if (!open) return <button type="button" className="adm-linkbtn" onClick={() => setOpen(true)} aria-label={t('Приход {sku}', { sku: r.sku })}>{t('+ Приход')}</button>
  const n = Number(qty)
  return (
    <span className="adm-inline">
      <input aria-label={t('Количество {sku}', { sku: r.sku })} inputMode="numeric" value={qty} onChange={(e) => setQty(e.target.value.replace(/\D/g, ''))} />
      <button type="button" className="adm-linkbtn" disabled={!(n > 0) || m.isPending} onClick={() => m.mutate()}>{t('ОК')}</button>
      <button type="button" className="adm-linkbtn" onClick={() => { setOpen(false); setErr('') }}>×</button>
      {err && <span role="alert" className="field-error">{err}</span>}
    </span>
  )
}

export function StockPage() {
  const { t } = useI18n()
  const { can } = useAuth()
  const [warehouse, setWarehouse] = useState('')
  const [onlyLow, setOnlyLow] = useState(false)
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [page, setPage] = useState(1)
  const wh = useQuery({ queryKey: ['adm-warehouses'], queryFn: adminApi.warehouses, retry: false })
  const q = useQuery({ queryKey: ['adm-stock', warehouse, onlyLow, term, page], queryFn: () => adminApi.stock({ warehouseId: warehouse, onlyLow, search: term, page }), retry: false })
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1

  return (
    <>
      <h1>{t('Склад')}</h1>
      <form className="adm-filters" onSubmit={(e) => { e.preventDefault(); setTerm(search.trim()); setPage(1) }}>
        <Select aria-label={t('Склад')} value={warehouse} onChange={(e) => { setWarehouse(e.target.value); setPage(1) }}>
          <option value="">{t('Все склады')}</option>
          {(wh.data ?? []).map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}
        </Select>
        <label className="co-choice"><input type="checkbox" checked={onlyLow} onChange={(e) => { setOnlyLow(e.target.checked); setPage(1) }} />{' '}{t('Только заканчивающиеся')}</label>
        <input aria-label={t('Поиск по складу')} placeholder={t('Название или SKU')} value={search} onChange={(e) => setSearch(e.target.value)} />
        <Button type="submit" variant="secondary">{t('Найти')}</Button>
      </form>
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.items.length === 0 ? <Empty icon="box">{t('Позиций не найдено.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Товар')}</th><th>SKU</th><th>{t('Склад')}</th><th>{t('Всего')}</th><th>{t('Резерв')}</th><th>{t('Доступно')}</th>{can('stock.adjust') && <th></th>}</tr></thead>
            <tbody>
              {q.data.items.map((r) => (
                <tr key={r.variantId + r.warehouseId}>
                  <td>{r.productName}<div className="adm-muted">{r.variantName}</div></td>
                  <td>{r.sku}</td><td>{r.warehouseName}</td><td>{r.quantity}</td><td>{r.reserved}</td>
                  <td>{r.available}{r.isLow && <span className="pill bad">{t('мало')}</span>}</td>
                  {can('stock.adjust') && <td><ReceiveCell r={r} /></td>}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      {pages > 1 && (
        <div className="acc-pager">
          <Button variant="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>{t('Назад')}</Button>
          <span>{page} / {pages}</span>
          <Button variant="secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>{t('Далее')}</Button>
        </div>
      )}
    </>
  )
}
