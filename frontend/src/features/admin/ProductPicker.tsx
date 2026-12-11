import { useState } from 'react'
import { useQueries, useQuery } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { useI18n } from '@/shared/i18n/I18n'
import { marketingApi } from './marketingApi'
import { Empty } from '@/shared/ui/Empty'

/** Выбор товаров поиском: выбранные показаны списком, порядок сохраняется. */
export function ProductPicker({ value, onChange }: { value: string[]; onChange: (ids: string[]) => void }) {
  const { t } = useI18n()
  const { can } = useAuth()
  const adminList = can('products.view')
  const [text, setText] = useState('')
  const [term, setTerm] = useState('')
  const [known, setKnown] = useState<Record<string, string>>({})
  const found = useQuery({ queryKey: ['adm-pick', term, adminList], queryFn: () => marketingApi.findProducts(term, adminList), enabled: !!term, retry: false })
  const names = useQueries({
    queries: value.map((id) => ({ queryKey: ['adm-product-name', id], queryFn: () => marketingApi.product(id), enabled: adminList && !known[id], retry: false })),
  })
  const search = () => setTerm(text.trim())

  return (
    <fieldset className="adm-roles">
      <legend>{t('Товары')}{value.length > 0 && ` (${value.length})`}</legend>
      {value.length === 0 && <p className="adm-muted">{t('Товары не выбраны.')}</p>}
      <ul className="adm-rows">
        {value.map((id, i) => {
          const name = known[id] ?? names[i]?.data?.name ?? id.slice(0, 8)
          return (
            <li key={id}><span>{name}</span>
              <button type="button" className="adm-linkbtn" aria-label={`${t('Убрать')}: ${name}`} onClick={() => onChange(value.filter((x) => x !== id))}>{t('Убрать')}</button>
            </li>
          )
        })}
      </ul>
      <div className="adm-inline adm-pick-search">
        <input aria-label={t('Найти товар')} placeholder={t('Название товара')} value={text} onChange={(e) => setText(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); search() } }} />
        <Button variant="secondary" onClick={search}>{t('Найти товар')}</Button>
      </div>
      {found.isError && <p role="alert" className="form-error">{messageOf(found.error)}</p>}
      {found.data && (found.data.items.length === 0 ? <Empty icon="box">{t('Ничего не найдено.')}</Empty> : (
        <ul className="adm-rows">
          {found.data.items.filter((p) => !value.includes(p.id)).map((p) => (
            <li key={p.id}><span>{p.name}</span>
              <button type="button" className="adm-linkbtn" aria-label={`${t('Добавить')}: ${p.name}`}
                onClick={() => { setKnown({ ...known, [p.id]: p.name }); onChange([...value, p.id]) }}>{t('Добавить')}</button>
            </li>
          ))}
        </ul>
      ))}
    </fieldset>
  )
}
