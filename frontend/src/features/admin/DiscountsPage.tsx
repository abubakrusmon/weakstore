import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { dateTime } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { marketingApi, type Discount, type DiscountInput } from './marketingApi'
import { ProductPicker } from './ProductPicker'
import { useCrud } from './useCrud'
import { Check, FormActions, FormError, fromLocalInput, MultiPick, QueryState, toLocalInput } from './ui'
import { Empty } from '@/shared/ui/Empty'

function Form({ item, busy, error, onSave, onCancel, onError }: {
  item: Discount | null; busy: boolean; error: string
  onSave: (v: DiscountInput) => void; onCancel: () => void; onError: (m: string) => void
}) {
  const { t } = useI18n()
  const [name, setName] = useState(item?.name ?? '')
  const [percent, setPercent] = useState(item ? String(item.percent) : '')
  const [starts, setStarts] = useState(toLocalInput(item?.startsAt))
  const [ends, setEnds] = useState(toLocalInput(item?.endsAt))
  const [categoryIds, setCategories] = useState(item?.categoryIds ?? [])
  const [productIds, setProducts] = useState(item?.productIds ?? [])
  const [active, setActive] = useState(item?.isActive ?? true)
  const categories = useQuery({ queryKey: ['adm-categories'], queryFn: marketingApi.categories, retry: false })
  const submit = (e: FormEvent) => {
    e.preventDefault()
    const value = Number(percent.replace(',', '.'))
    if (!name.trim()) return onError(t('Укажите название'))
    if (!(value > 0 && value < 100)) return onError(t('Скидка — больше 0 и меньше 100 %.'))
    onSave({ name: name.trim(), percent: value, startsAt: fromLocalInput(starts), endsAt: fromLocalInput(ends), categoryIds, productIds, isActive: active })
  }
  return (
    <form className="acc-form" onSubmit={submit} noValidate aria-label={t(item ? 'Правка скидки' : 'Новая скидка')}>
      <Input label={t('Название')} value={name} onChange={(e) => setName(e.target.value)} />
      <Input label={t('Скидка, %')} inputMode="decimal" value={percent} onChange={(e) => setPercent(e.target.value)} />
      <Input label={t('Действует с')} type="datetime-local" value={starts} onChange={(e) => setStarts(e.target.value)} />
      <Input label={t('Действует до')} type="datetime-local" value={ends} onChange={(e) => setEnds(e.target.value)} />
      <MultiPick legend={t('Категории')} options={(categories.data ?? []).map((x) => ({ id: x.id, label: x.name }))} value={categoryIds} onChange={setCategories} />
      <ProductPicker value={productIds} onChange={setProducts} />
      <p className="adm-muted">{t('Без категорий и товаров скидка действует на весь каталог.')}</p>
      {item && <Check label={t('Включена')} checked={active} onChange={setActive} />}
      <FormError text={error} />
      <FormActions busy={busy} onCancel={onCancel} />
    </form>
  )
}

export function DiscountsPage() {
  const { t } = useI18n()
  const c = useCrud({ key: 'adm-discounts', list: marketingApi.discounts, save: marketingApi.saveDiscount, remove: marketingApi.deleteDiscount })
  return (
    <>
      <div className="adm-head"><h1>{t('Скидки')}</h1>{!c.editing && <Button onClick={() => c.open('new')}>{t('Добавить скидку')}</Button>}</div>
      {c.editing && <Form key={c.editing === 'new' ? 'new' : c.editing.id} item={c.editing === 'new' ? null : c.editing} busy={c.save.isPending} error={c.err}
        onSave={(v) => c.save.mutate(v)} onCancel={() => c.open(null)} onError={c.setErr} />}
      {!c.editing && <FormError text={c.err} />}
      <QueryState q={c.q} />
      {c.q.data && (c.q.data.length === 0 ? <Empty icon="tag">{t('Скидок пока нет.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Название')}</th><th>{t('Скидка')}</th><th>{t('Период')}</th><th>{t('Статус')}</th><th></th></tr></thead>
            <tbody>
              {c.q.data.map((x) => (
                <tr key={x.id}>
                  <td>{x.name}</td><td>{x.percent} %</td>
                  <td>{x.startsAt ? dateTime(x.startsAt) : '—'} … {x.endsAt ? dateTime(x.endsAt) : '—'}</td>
                  <td><span className={'pill ' + (x.isRunning ? 'ok' : '')}>{t(x.isRunning ? 'Действует' : x.isActive ? 'Вне периода' : 'Выключена')}</span></td>
                  <td><span className="adm-inline">
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${x.name}`} onClick={() => c.open(x)}>{t('Изменить')}</button>
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${x.name}`} onClick={() => c.confirmRemove(x.id, t('Удалить «{name}»?', { name: x.name }))}>{t('Удалить')}</button>
                  </span></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
    </>
  )
}
