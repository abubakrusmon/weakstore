import { Select } from '@/shared/ui/Select'
import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { money } from '@/shared/lib/format'
import { adminApi, productStatusLabel, type AdminVariant } from './adminApi'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'

function PriceCell({ v }: { v: AdminVariant }) {
  const { t } = useI18n()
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
  if (!edit) return <>{money(v.price)} {can('prices.edit') && <button type="button" className="adm-linkbtn" onClick={() => setEdit(true)} aria-label={t('Изменить цену {sku}', { sku: v.sku })}>{t('изм.')}</button>}</>
  return (
    <span className="adm-inline">
      <input aria-label={t('Цена {sku}', { sku: v.sku })} inputMode="decimal" value={val} onChange={(e) => setVal(e.target.value)} />
      <button type="button" className="adm-linkbtn" onClick={() => save.mutate()}>{t('ОК')}</button>
      <button type="button" className="adm-linkbtn" onClick={() => { setEdit(false); setErr('') }}>×</button>
      {err && <span role="alert" className="field-error">{err}</span>}
    </span>
  )
}

export function AdminProductsPage() {
  const { t } = useI18n()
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
      <div className="adm-head">
        <h1>{t('Товары')}</h1>
        {can('products.import') && <Link to="/admin/products/import" className="btn btn-secondary">{t('Импорт и экспорт')}</Link>}
        {can('products.create') && <Link to="/admin/products/new" className="btn btn-primary">{t('Добавить товар')}</Link>}
      </div>
      <form className="adm-filters" onSubmit={(e) => { e.preventDefault(); setTerm(search.trim()); setPage(1) }}>
        <Select aria-label={t('Статус товара')} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1) }}>
          <option value="">{t('Все')}</option><option value="Published">{t('Опубликованные')}</option><option value="Draft">{t('Черновики')}</option><option value="Hidden">{t('Скрытые')}</option>
        </Select>
        <input aria-label={t('Поиск по товарам')} placeholder={t('Название')} value={search} onChange={(e) => setSearch(e.target.value)} />
        <Button type="submit" variant="secondary">{t('Найти')}</Button>
      </form>
      {err && <p role="alert" className="form-error">{err}</p>}
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.items.length === 0 ? <Empty icon="phone">{t('Товаров не найдено.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Товар')}</th><th>{t('Статус')}</th><th>{t('Вариант')}</th><th>{t('Цена')}</th><th>{t('Остаток')}</th>{can('products.delete') && <th></th>}</tr></thead>
            <tbody>
              {q.data.items.flatMap((p) => (p.variants.length === 0 ? [{ p, v: null as AdminVariant | null }] : p.variants.map((v) => ({ p, v })))).map(({ p, v }, idx) => (
                <tr key={p.id + (v?.id ?? idx)}>
                  <td>{v === p.variants[0] || !v ? (can('products.edit') ? <Link to={`/admin/products/${p.id}`} className="acc-link">{p.name}</Link> : p.name) : ''}</td>
                  <td>{v === p.variants[0] || !v ? <span className="pill">{t(productStatusLabel(p.status))}</span> : ''}</td>
                  <td>{v ? `${v.name} (${v.sku})` : '—'}</td>
                  <td>{v ? <PriceCell v={v} /> : '—'}</td>
                  <td>{v ? t('{available} (резерв {reserved})', { available: v.quantity - v.reserved, reserved: v.reserved }) : '—'}</td>
                  {can('products.delete') && <td>{v === p.variants[0] || !v ? <button type="button" className="adm-linkbtn" onClick={() => { if (window.confirm(t('Удалить «{name}»?', { name: p.name }))) del.mutate(p.id) }}>{t('Удалить')}</button> : ''}</td>}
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
