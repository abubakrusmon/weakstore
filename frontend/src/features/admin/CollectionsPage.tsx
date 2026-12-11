import { useState, type FormEvent } from 'react'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { marketingApi, type Collection, type CollectionInput } from './marketingApi'
import { ProductPicker } from './ProductPicker'
import { useCrud } from './useCrud'
import { Check, FormActions, FormError, QueryState, Textarea } from './ui'
import { Empty } from '@/shared/ui/Empty'

function Form({ item, busy, error, onSave, onCancel, onError }: {
  item: Collection | null; busy: boolean; error: string
  onSave: (v: CollectionInput) => void; onCancel: () => void; onError: (m: string) => void
}) {
  const { t } = useI18n()
  const [title, setTitle] = useState(item?.title ?? '')
  const [slug, setSlug] = useState(item?.slug ?? '')
  const [description, setDescription] = useState(item?.description ?? '')
  const [sort, setSort] = useState(String(item?.sortOrder ?? 0))
  const [productIds, setProducts] = useState(item?.productIds ?? [])
  const [active, setActive] = useState(item?.isActive ?? true)
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!title.trim()) return onError(t('Укажите заголовок'))
    if (!/^[a-z0-9]+(-[a-z0-9]+)*$/.test(slug)) return onError(t('Slug: латинские буквы, цифры и дефисы.'))
    onSave({ title: title.trim(), slug, description: description.trim() || null, sortOrder: Number(sort) || 0, productIds, isActive: active })
  }
  return (
    <form className="acc-form" onSubmit={submit} noValidate aria-label={t(item ? 'Правка подборки' : 'Новая подборка')}>
      <Input label={t('Заголовок')} value={title} onChange={(e) => setTitle(e.target.value)} />
      <Input label={t('Адрес страницы (slug)')} value={slug} onChange={(e) => setSlug(e.target.value.toLowerCase().trim())} />
      <Textarea label={t('Описание')} value={description} onChange={(e) => setDescription(e.target.value)} />
      <Input label={t('Порядок')} inputMode="numeric" value={sort} onChange={(e) => setSort(e.target.value)} />
      <ProductPicker value={productIds} onChange={setProducts} />
      <Check label={t('Включена')} checked={active} onChange={setActive} />
      <FormError text={error} />
      <FormActions busy={busy} onCancel={onCancel} />
    </form>
  )
}

export function CollectionsPage() {
  const { t } = useI18n()
  const c = useCrud({ key: 'adm-collections', list: marketingApi.collections, save: marketingApi.saveCollection, remove: marketingApi.deleteCollection })
  return (
    <>
      <div className="adm-head"><h1>{t('Подборки')}</h1>{!c.editing && <Button onClick={() => c.open('new')}>{t('Добавить подборку')}</Button>}</div>
      {c.editing && <Form key={c.editing === 'new' ? 'new' : c.editing.id} item={c.editing === 'new' ? null : c.editing} busy={c.save.isPending} error={c.err}
        onSave={(v) => c.save.mutate(v)} onCancel={() => c.open(null)} onError={c.setErr} />}
      {!c.editing && <FormError text={c.err} />}
      <QueryState q={c.q} />
      {c.q.data && (c.q.data.length === 0 ? <Empty icon="box">{t('Подборок пока нет.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Заголовок')}</th><th>Slug</th><th>{t('Товаров')}</th><th>{t('Статус')}</th><th></th></tr></thead>
            <tbody>
              {c.q.data.map((x) => (
                <tr key={x.id}>
                  <td>{x.title}</td><td>{x.slug}</td><td>{x.productIds.length}</td>
                  <td>{x.isActive ? <span className="pill ok">{t('Включена')}</span> : <span className="pill">{t('Выключена')}</span>}</td>
                  <td><span className="adm-inline">
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${x.title}`} onClick={() => c.open(x)}>{t('Изменить')}</button>
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${x.title}`} onClick={() => c.confirmRemove(x.id, t('Удалить «{name}»?', { name: x.title }))}>{t('Удалить')}</button>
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
