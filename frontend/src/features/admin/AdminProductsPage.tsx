import { Select } from '@/shared/ui/Select'
import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { money } from '@/shared/lib/format'
import { adminApi, productStatusLabel, type AdminVariant } from './adminApi'

function PriceCell({ v }: { v: AdminVariant }) {
  const qc = useQueryClient()
  const { can } = useAuth()
  const [edit, setEdit] = useState(false)
  const [val, setVal] = useState(String(v.price))
  const [err, setErr] = useState('')
  const save = useMutation({
    mutationFn: () => adminApi.changePrice(v.id, Number(val.replace(',', '.')), v.oldPrice),
    onSuccess: () => { setEdit(false); setErr(''); void qc.invalidateQueries({ queryKey: ['adm-products'] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  if (!edit) return <>{money(v.price)} {can('prices.edit') && <button type="button" className="adm-linkbtn" onClick={() => setEdit(true)} aria-label={`Изменить цену ${v.sku}`}>изм.</button>}</>
  return (
    <span className="adm-inline">
      <input aria-label={`Цена ${v.sku}`} inputMode="decimal" value={val} onChange={(e) => setVal(e.target.value)} />
      <button type="button" className="adm-linkbtn" onClick={() => save.mutate()}>ОК</button>
      <button type="button" className="adm-linkbtn" onClick={() => { setEdit(false); setErr('') }}>×</button>
      {err && <span role="alert" className="field-error">{err}</span>}
    </span>
  )
}

export function AdminProductsPage() {
  const { can } = useAuth()
  const qc = useQueryClient()
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [status, setStatus] = useState('')
  const [page, setPage] = useState(1)
  const [err, setErr] = useState('')
  const q = useQuery({ queryKey: ['adm-products', term, status, page], queryFn: () => adminApi.products({ search: term, status, page }), retry: false })
  const del = useMutation({ mutationFn: adminApi.deleteProduct, onSuccess: () => void qc.invalidateQueries({ queryKey: ['adm-products'] }), onError: (e) => setErr(messageOf(e)) })
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1

  return (
    <>
      <h1>Товары</h1>
      <form className="adm-filters" onSubmit={(e) => { e.preventDefault(); setTerm(search.trim()); setPage(1) }}>
        <Select aria-label="Статус товара" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1) }}>
          <option value="">Все</option><option value="Published">Опубликованные</option><option value="Draft">Черновики</option><option value="Hidden">Скрытые</option>
        </Select>
        <input aria-label="Поиск по товарам" placeholder="Название" value={search} onChange={(e) => setSearch(e.target.value)} />
        <Button type="submit" variant="secondary">Найти</Button>
      </form>
      {err && <p role="alert" className="form-error">{err}</p>}
      {q.isPending && <p aria-busy="true">Загрузка…</p>}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.items.length === 0 ? <p className="adm-muted">Товаров не найдено.</p> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>Товар</th><th>Статус</th><th>Вариант</th><th>Цена</th><th>Остаток</th>{can('products.delete') && <th></th>}</tr></thead>
            <tbody>
              {q.data.items.flatMap((p) => (p.variants.length === 0 ? [{ p, v: null as AdminVariant | null }] : p.variants.map((v) => ({ p, v })))).map(({ p, v }, idx) => (
                <tr key={p.id + (v?.id ?? idx)}>
                  <td>{v === p.variants[0] || !v ? p.name : ''}</td>
                  <td>{v === p.variants[0] || !v ? <span className="pill">{productStatusLabel(p.status)}</span> : ''}</td>
                  <td>{v ? `${v.name} (${v.sku})` : '—'}</td>
                  <td>{v ? <PriceCell v={v} /> : '—'}</td>
                  <td>{v ? `${v.quantity - v.reserved} (резерв ${v.reserved})` : '—'}</td>
                  {can('products.delete') && <td>{v === p.variants[0] || !v ? <button type="button" className="adm-linkbtn" onClick={() => { if (window.confirm(`Удалить «${p.name}»?`)) del.mutate(p.id) }}>Удалить</button> : ''}</td>}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      {pages > 1 && (
        <div className="acc-pager">
          <Button variant="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>Назад</Button>
          <span>{page} / {pages}</span>
          <Button variant="secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>Далее</Button>
        </div>
      )}
    </>
  )
}
