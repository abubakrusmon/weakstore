import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { money } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'
import { shopperApi } from './shopperApi'
import { useCompare } from './compareStore'
import './shopper.css'

export function ComparePage() {
  const { t } = useI18n()
  const { list, remove, clear } = useCompare()
  const [onlyDiff, setOnlyDiff] = useState(false)
  const slugs = list.map((x) => x.slug)
  const enough = slugs.length >= 2
  const q = useQuery({ queryKey: ['compare', slugs], queryFn: () => shopperApi.compare(slugs), enabled: enough, retry: false })
  const value = (v: string | null, unit: string | null) =>
    v === null || v === '' ? '—' : v === 'true' ? t('Да') : v === 'false' ? t('Нет') : unit ? `${v} ${unit}` : v

  return (
    <section className="container shopper">
      <h1>{t('Сравнение')}</h1>
      {list.length > 0 && (
        <ul className="cmp-picked">
          {list.map((x) => (
            <li key={x.slug}><Link to={`/product/${x.slug}`}>{x.name}</Link>
              <button type="button" aria-label={t('Убрать из сравнения: {n}', { n: x.name })} onClick={() => remove(x.slug)}>×</button></li>
          ))}
          <li><button type="button" className="link-btn" onClick={clear}>{t('Очистить')}</button></li>
        </ul>
      )}
      {!enough && <Empty icon="compare">{t('Добавьте хотя бы два товара из одной категории.')} <Link to="/catalog">{t('Открыть каталог')}</Link></Empty>}
      {enough && q.isPending && <Skeleton variant="table" />}
      {enough && q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {enough && q.data && (
        <>
          <label className="co-choice"><input type="checkbox" checked={onlyDiff} onChange={(e) => setOnlyDiff(e.target.checked)} /> {t('Только различия')}</label>
          <div className="cmp-wrap">
            <table className="cmp">
              <thead>
                <tr><th></th>{q.data.products.map((p) => <th key={p.id} scope="col"><Link to={`/product/${p.slug}`}>{p.image && <img src={p.image} alt="" />}<span>{p.name}</span></Link></th>)}</tr>
              </thead>
              <tbody>
                <tr><th scope="row">{t('Цена')}</th>{q.data.products.map((p) => <td key={p.id}>{money(p.priceFrom)}</td>)}</tr>
                <tr><th scope="row">{t('Гарантия')}</th>{q.data.products.map((p) => <td key={p.id}>{p.warrantyMonths ? t('{n} мес.', { n: p.warrantyMonths }) : '—'}</td>)}</tr>
                {q.data.rows.filter((r) => !onlyDiff || r.differs).map((r) => (
                  <tr key={r.code} className={r.differs ? 'diff' : undefined}><th scope="row">{r.name}</th>{r.values.map((v, i) => <td key={i}>{value(v, r.unit)}</td>)}</tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </section>
  )
}
