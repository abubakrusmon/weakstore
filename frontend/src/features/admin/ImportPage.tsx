import { useRef, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { useI18n } from '@/shared/i18n/I18n'
import { catalogAdminApi } from './catalogAdminApi'
import { FormError } from './ui'

const MAX_BYTES = 5 * 1024 * 1024

export function ImportPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [file, setFile] = useState<File | null>(null)
  const [problem, setProblem] = useState('')
  const input = useRef<HTMLInputElement>(null)
  const run = useMutation({
    mutationFn: (v: { file: File; apply: boolean }) => catalogAdminApi.importProducts(v.file, v.apply),
    onSuccess: (r) => { if (r.applied) void qc.invalidateQueries({ queryKey: ['adm-products'] }) },
  })
  const exporting = useMutation({ mutationFn: catalogAdminApi.exportProducts })
  const r = run.data

  const pick = (f: File | undefined) => {
    run.reset(); setProblem(''); setFile(null)
    if (!f) return
    if (f.size > MAX_BYTES) return setProblem(t('Файл слишком большой (максимум 5 МБ).'))
    setFile(f)
    run.mutate({ file: f, apply: false })
  }

  return (
    <>
      <div className="adm-head"><h1>{t('Импорт и экспорт товаров')}</h1><Link to="/admin/products" className="acc-link">{t('К товарам')}</Link></div>
      <section className="adm-panel" aria-label={t('Экспорт')}>
        <h2>{t('Экспорт')}</h2>
        <div className="adm-inline">
          <Button variant="secondary" disabled={exporting.isPending} onClick={() => exporting.mutate('xlsx')}>{t('Скачать Excel')}</Button>
          <Button variant="secondary" disabled={exporting.isPending} onClick={() => exporting.mutate('csv')}>{t('Скачать CSV')}</Button>
        </div>
        <FormError text={exporting.isError ? messageOf(exporting.error) : ''} />
      </section>
      <section className="adm-panel" aria-label={t('Импорт')}>
        <h2>{t('Импорт')}</h2>
        <p className="adm-muted">{t('Столбцы: sku (обязателен), product_slug, product_name, category_slug, brand, variant_name, price, old_price, weight_grams, status. Пустая ячейка — «не менять». До 5 МБ и 5000 строк.')}</p>
        <input ref={input} type="file" accept=".xlsx,.csv" aria-label={t('Файл с товарами')} onChange={(e) => { pick(e.target.files?.[0]); e.target.value = '' }} />
        {file && <p className="adm-muted">{file.name}</p>}
        <FormError text={problem || (run.isError ? messageOf(run.error) : '')} />
        {run.isPending && <p aria-busy="true">{t('Проверяем файл…')}</p>}
        {r && (
          <div role="status" className="adm-list">
            <strong>{t(r.applied ? 'Импорт выполнен.' : 'Предпросмотр: изменения ещё не сохранены.')}</strong>
            <ul className="adm-rows">
              <li><span>{t('Строк в файле')}</span><b>{r.rows}</b></li>
              <li><span>{t('Новых товаров')}</span><b>{r.productsCreated}</b></li>
              <li><span>{t('Новых вариантов')}</span><b>{r.variantsCreated}</b></li>
              <li><span>{t('Изменится вариантов')}</span><b>{r.variantsUpdated}</b></li>
              <li><span>{t('Без изменений')}</span><b>{r.unchanged}</b></li>
              <li><span>{t('Ошибок')}</span><b>{r.errors.length}</b></li>
            </ul>
          </div>
        )}
        {r && r.errors.length > 0 && (
          <>
            <p className="adm-muted">{t('Пока есть ошибки, файл не применяется целиком.')}</p>
            <div className="adm-table-wrap">
              <table className="adm-table">
                <thead><tr><th>{t('Строка')}</th><th>{t('Столбец')}</th><th>{t('Ошибка')}</th></tr></thead>
                <tbody>{r.errors.map((e, i) => <tr key={i}><td>{e.row}</td><td>{e.column ?? '—'}</td><td>{e.message}</td></tr>)}</tbody>
              </table>
            </div>
          </>
        )}
        {r && !r.applied && file && r.errors.length === 0 && (
          <div><Button aria-busy={run.isPending} disabled={run.isPending} onClick={() => run.mutate({ file, apply: true })}>{t('Применить')}</Button></div>
        )}
      </section>
    </>
  )
}
