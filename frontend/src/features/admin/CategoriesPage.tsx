import { useState, type FormEvent } from 'react'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { slugify } from './slugify'
import type { AttributeDef, Brand } from './adminApi'
import type { Category } from './marketingApi'
import { catalogAdminApi, type AttributeInput, type AttributeType, type CategoryInput } from './catalogAdminApi'
import { useCrud } from './useCrud'
import { Check, Choice, FormActions, FormError, QueryState, Textarea } from './ui'
import { Empty } from '@/shared/ui/Empty'

const typeName: Record<AttributeType, string> = { Text: 'Текст', Number: 'Число', Choice: 'Выбор из списка', Bool: 'Да/нет' }

/** Дерево в плоский список с глубиной вложенности. */
function tree(list: Category[], parentId: string | null = null, depth = 0): { c: Category; depth: number }[] {
  return list.filter((c) => c.parentId === parentId).sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
    .flatMap((c) => [{ c, depth }, ...(depth < 8 ? tree(list, c.id, depth + 1) : [])])
}

function CategoryForm({ item, all, busy, error, onSave, onCancel, onError }: {
  item: Category | null; all: Category[]; busy: boolean; error: string
  onSave: (v: CategoryInput) => void; onCancel: () => void; onError: (m: string) => void
}) {
  const { t } = useI18n()
  const [name, setName] = useState(item?.name ?? '')
  const [slug, setSlug] = useState(item?.slug ?? '')
  const [parent, setParent] = useState(item?.parentId ?? '')
  const [sort, setSort] = useState(String(item?.sortOrder ?? 0))
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!name.trim()) return onError(t('Укажите название'))
    if (!slug) return onError(t('Slug: латинские буквы, цифры и дефисы.'))
    onSave({ name: name.trim(), slug, parentId: parent || null, sortOrder: Number(sort) || 0 })
  }
  return (
    <form className="acc-form" onSubmit={submit} noValidate aria-label={t(item ? 'Правка категории' : 'Новая категория')}>
      <Input label={t('Название категории')} value={name} onChange={(e) => { setName(e.target.value); if (!item) setSlug(slugify(e.target.value)) }} />
      <Input label={t('Адрес страницы (slug)')} value={slug} onChange={(e) => setSlug(e.target.value.toLowerCase().trim())} />
      <Choice label={t('Родительская категория')} value={parent} onChange={setParent}>
        <option value="">{t('Без родителя')}</option>
        {all.filter((c) => c.id !== item?.id).map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
      </Choice>
      <Input label={t('Порядок')} inputMode="numeric" value={sort} onChange={(e) => setSort(e.target.value)} />
      <FormError text={error} />
      <FormActions busy={busy} onCancel={onCancel} />
    </form>
  )
}

function AttributeForm({ item, busy, error, onSave, onCancel, onError }: {
  item: AttributeDef | null; busy: boolean; error: string
  onSave: (v: AttributeInput) => void; onCancel: () => void; onError: (m: string) => void
}) {
  const { t } = useI18n()
  const [name, setName] = useState(item?.name ?? '')
  const [code, setCode] = useState(item?.code ?? '')
  const [type, setType] = useState((item?.type as AttributeType) ?? 'Text')
  const [unit, setUnit] = useState(item?.unit ?? '')
  const [options, setOptions] = useState(item?.options.join('\n') ?? '')
  const [filterable, setFilterable] = useState(item?.isFilterable ?? true)
  const [comparable, setComparable] = useState(item?.isComparable ?? true)
  const [sort, setSort] = useState(String(item?.sortOrder ?? 0))
  const submit = (e: FormEvent) => {
    e.preventDefault()
    const list = options.split('\n').map((x) => x.trim()).filter(Boolean)
    if (!name.trim() || !code.trim()) return onError(t('Укажите название и код'))
    if (type === 'Choice' && list.length === 0) return onError(t('Добавьте варианты выбора'))
    onSave({ name: name.trim(), code: code.trim().toLowerCase(), type, unit: unit.trim() || null, options: type === 'Choice' ? list : [], isFilterable: filterable, isComparable: comparable, sortOrder: Number(sort) || 0 })
  }
  return (
    <form className="acc-form" onSubmit={submit} noValidate aria-label={t(item ? 'Правка характеристики' : 'Новая характеристика')}>
      <Input label={t('Название характеристики')} value={name} onChange={(e) => { setName(e.target.value); if (!item) setCode(slugify(e.target.value).replace(/-/g, '_')) }} />
      <Input label={t('Код')} value={code} onChange={(e) => setCode(e.target.value)} />
      <Choice label={t('Тип значения')} value={type} onChange={(v) => setType(v as AttributeType)}>
        {(Object.keys(typeName) as AttributeType[]).map((k) => <option key={k} value={k}>{t(typeName[k])}</option>)}
      </Choice>
      <Input label={t('Единица измерения')} value={unit} onChange={(e) => setUnit(e.target.value)} />
      {type === 'Choice' && <Textarea label={t('Варианты (по одному в строке)')} value={options} onChange={(e) => setOptions(e.target.value)} />}
      <Input label={t('Порядок')} inputMode="numeric" value={sort} onChange={(e) => setSort(e.target.value)} />
      <Check label={t('Показывать в фильтрах')} checked={filterable} onChange={setFilterable} />
      <Check label={t('Участвует в сравнении')} checked={comparable} onChange={setComparable} />
      <FormError text={error} />
      <FormActions busy={busy} onCancel={onCancel} />
    </form>
  )
}

function Attributes({ category }: { category: Category }) {
  const { t } = useI18n()
  const c = useCrud<AttributeDef, AttributeInput>({
    key: `adm-attributes-${category.id}`,
    list: () => catalogAdminApi.attributes(category.id),
    save: (id, input) => catalogAdminApi.saveAttribute(category.id, id, input),
    remove: catalogAdminApi.deleteAttribute,
  })
  return (
    <section className="adm-panel" aria-label={t('Характеристики: {name}', { name: category.name })}>
      <div className="adm-head"><h2>{t('Характеристики: {name}', { name: category.name })}</h2>{!c.editing && <Button variant="secondary" onClick={() => c.open('new')}>{t('Добавить характеристику')}</Button>}</div>
      {c.editing && <AttributeForm key={c.editing === 'new' ? 'new' : c.editing.id} item={c.editing === 'new' ? null : c.editing} busy={c.save.isPending} error={c.err}
        onSave={(v) => c.save.mutate(v)} onCancel={() => c.open(null)} onError={c.setErr} />}
      {!c.editing && <FormError text={c.err} />}
      <QueryState q={c.q} />
      {c.q.data && (c.q.data.length === 0 ? <Empty icon="tag">{t('Характеристик пока нет.')}</Empty> : (
        <ul className="adm-rows">
          {c.q.data.map((a) => (
            <li key={a.id}>
              <span>{a.name} <small className="adm-muted">{a.code} · {t(typeName[a.type as AttributeType] ?? a.type)}{a.unit ? `, ${a.unit}` : ''}</small></span>
              <span className="adm-inline">
                <button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${a.name}`} onClick={() => c.open(a)}>{t('Изменить')}</button>
                <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${a.name}`} onClick={() => c.confirmRemove(a.id, t('Удалить «{name}»? Значения у товаров тоже пропадут.', { name: a.name }))}>{t('Удалить')}</button>
              </span>
            </li>
          ))}
        </ul>
      ))}
    </section>
  )
}

function Brands() {
  const { t } = useI18n()
  const c = useCrud<Brand, string>({ key: 'adm-brands', list: catalogAdminApi.brands, save: catalogAdminApi.saveBrand, remove: catalogAdminApi.deleteBrand })
  const [name, setName] = useState('')
  const open = (b: Brand | 'new') => { c.open(b); setName(b === 'new' ? '' : b.name) }
  const submit = (e: FormEvent) => { e.preventDefault(); if (!name.trim()) return c.setErr(t('Укажите название')); c.save.mutate(name.trim()) }
  return (
    <section className="adm-panel" aria-label={t('Бренды')}>
      <div className="adm-head"><h2>{t('Бренды')}</h2>{!c.editing && <Button variant="secondary" onClick={() => open('new')}>{t('Добавить бренд')}</Button>}</div>
      {c.editing && (
        <form className="acc-form" onSubmit={submit} noValidate aria-label={t(c.editing === 'new' ? 'Новый бренд' : 'Правка бренда')}>
          <Input label={t('Название бренда')} value={name} onChange={(e) => setName(e.target.value)} />
          <FormError text={c.err} />
          <FormActions busy={c.save.isPending} onCancel={() => c.open(null)} />
        </form>
      )}
      {!c.editing && <FormError text={c.err} />}
      <QueryState q={c.q} />
      {c.q.data && (
        <ul className="adm-rows">
          {c.q.data.map((b) => (
            <li key={b.id}><span>{b.name}</span>
              <span className="adm-inline">
                <button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${b.name}`} onClick={() => open(b)}>{t('Изменить')}</button>
                <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${b.name}`} onClick={() => c.confirmRemove(b.id, t('Удалить «{name}»?', { name: b.name }))}>{t('Удалить')}</button>
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

export function CategoriesPage() {
  const { t } = useI18n()
  const c = useCrud<Category, CategoryInput>({ key: 'adm-categories', list: catalogAdminApi.categories, save: catalogAdminApi.saveCategory, remove: catalogAdminApi.deleteCategory })
  const [selected, setSelected] = useState('')
  const all = c.q.data ?? []
  const current = all.find((x) => x.id === selected)
  return (
    <>
      <div className="adm-head"><h1>{t('Категории и бренды')}</h1>{!c.editing && <Button onClick={() => c.open('new')}>{t('Добавить категорию')}</Button>}</div>
      {c.editing && <CategoryForm key={c.editing === 'new' ? 'new' : c.editing.id} item={c.editing === 'new' ? null : c.editing} all={all} busy={c.save.isPending} error={c.err}
        onSave={(v) => c.save.mutate(v)} onCancel={() => c.open(null)} onError={c.setErr} />}
      {!c.editing && <FormError text={c.err} />}
      <div className="adm-two">
        <section className="adm-panel" aria-label={t('Категории')}>
          <h2>{t('Категории')}</h2>
          <QueryState q={c.q} />
          <ul className="adm-rows">
            {tree(all).map(({ c: x, depth }) => (
              <li key={x.id}>
                <span style={{ paddingLeft: depth * 18 }}>{x.name} <small className="adm-muted">{x.slug}</small></span>
                <span className="adm-inline">
                  <button type="button" className="adm-linkbtn" aria-pressed={selected === x.id} aria-label={`${t('Характеристики')}: ${x.name}`} onClick={() => setSelected(x.id)}>{t('Характеристики')}</button>
                  <button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${x.name}`} onClick={() => c.open(x)}>{t('Изменить')}</button>
                  <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${x.name}`} onClick={() => c.confirmRemove(x.id, t('Удалить «{name}»?', { name: x.name }))}>{t('Удалить')}</button>
                </span>
              </li>
            ))}
          </ul>
        </section>
        <Brands />
      </div>
      {current && <Attributes key={current.id} category={current} />}
    </>
  )
}
