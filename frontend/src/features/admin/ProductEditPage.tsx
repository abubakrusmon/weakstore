import { useEffect, useState, type ChangeEvent, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { catalogApi } from '@/features/catalog/catalogApi'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { Select } from '@/shared/ui/Select'
import { adminApi, type AdminProduct, type VariantDraft } from './adminApi'
import { slugify } from './slugify'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'


interface Row { key: string; id?: string; sku: string; name: string; price: string; oldPrice: string; weight: string; qty: string; active: boolean; options: string }
let seq = 0
const blank = (): Row => ({ key: `n${++seq}`, sku: '', name: '', price: '', oldPrice: '', weight: '0', qty: '0', active: true, options: '' })
const optText = (o?: Record<string, string> | null) => Object.entries(o ?? {}).map(([k, v]) => `${k}: ${v}`).join('; ')
const parseOpts = (s: string): Record<string, string> => Object.fromEntries(s.split(';').map((p) => p.split(':').map((x) => x.trim())).filter((p) => p[0] && p[1]).map((p) => [p[0], p.slice(1).join(':')]))
const num = (s: string) => Number(s.replace(',', '.'))

export function ProductEditPage() {
  const { t } = useI18n()
  const { id } = useParams()
  const isNew = !id
  const nav = useNavigate()
  const qc = useQueryClient()
  const cats = useQuery({ queryKey: ['adm-cats'], queryFn: catalogApi.categories })
  const brands = useQuery({ queryKey: ['adm-brands'], queryFn: adminApi.brands, retry: false })
  const prod = useQuery({ queryKey: ['adm-product', id], queryFn: () => adminApi.product(id!), enabled: !isNew, retry: false })

  const [categoryId, setCategoryId] = useState('')
  const [brandId, setBrandId] = useState('')
  const [name, setName] = useState('')
  const [slug, setSlug] = useState('')
  const [slugTouched, setSlugTouched] = useState(false)
  const [description, setDescription] = useState('')
  const [status, setStatus] = useState<AdminProduct['status']>('Draft')
  const [warranty, setWarranty] = useState('0')
  const [pack, setPack] = useState('')
  const [attrs, setAttrs] = useState<Record<string, string>>({})
  const [rows, setRows] = useState<Row[]>([blank()])
  const [images, setImages] = useState<string[]>([])
  const [err, setErr] = useState('')
  const [saved, setSaved] = useState(false)

  useEffect(() => {
    const p = prod.data
    if (!p) return
    setCategoryId(p.categoryId ?? ''); setBrandId(p.brandId ?? ''); setName(p.name); setSlug(p.slug); setSlugTouched(true)
    setDescription(p.description ?? ''); setStatus(p.status); setWarranty(String(p.warrantyMonths ?? 0)); setPack((p.packageContents ?? []).join('\n'))
    setAttrs({ ...(p.attributes ?? {}) }); setImages(p.images)
    setRows(p.variants.map((v) => ({ key: v.id, id: v.id, sku: v.sku, name: v.name, price: String(v.price), oldPrice: v.oldPrice == null ? '' : String(v.oldPrice), weight: String(v.weightGrams ?? 0), qty: String(v.quantity), active: v.isActive, options: optText(v.options) })))
  }, [prod.data])

  const defs = useQuery({ queryKey: ['adm-attr-defs', categoryId], queryFn: () => adminApi.attributeDefs(categoryId), enabled: !!categoryId, retry: false })

  const setRow = (key: string, patch: Partial<Row>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...patch } : r)))

  const validate = (): string | null => {
    if (!categoryId) return t('Выберите категорию')
    if (!name.trim()) return t('Укажите название')
    if (!slug.trim()) return t('Укажите адрес страницы (slug)')
    if (rows.length === 0) return t('Нужен хотя бы один вариант')
    for (const r of rows) {
      if (!r.sku.trim() || !r.name.trim()) return t('У каждого варианта нужны артикул и название')
      if (!(num(r.price) >= 0) || r.price.trim() === '') return t('Укажите цену варианта {sku}', { sku: r.sku })
      if (r.oldPrice.trim() !== '' && !(num(r.oldPrice) >= 0)) return t('Старая цена варианта {sku} некорректна', { sku: r.sku })
    }
    if (new Set(rows.map((r) => r.sku.trim())).size !== rows.length) return t('Артикулы вариантов должны быть уникальны')
    return null
  }

  const save = useMutation({
    mutationFn: () => {
      const b = {
        categoryId, brandId: brandId || null, name: name.trim(), slug: slug.trim(), description: description.trim() || null, status,
        warrantyMonths: Math.max(0, Math.round(num(warranty) || 0)), packageContents: pack.split('\n').map((x) => x.trim()).filter(Boolean),
        attributes: Object.fromEntries(Object.entries(attrs).map(([k, v]) => [k, v.trim() === '' ? null : v.trim()])),
      }
      const vs: VariantDraft[] = rows.map((r) => ({
        id: r.id, sku: r.sku.trim(), name: r.name.trim(), price: num(r.price), oldPrice: r.oldPrice.trim() === '' ? null : num(r.oldPrice),
        weightGrams: Math.max(0, Math.round(num(r.weight) || 0)), initialQuantity: Math.max(0, Math.round(num(r.qty) || 0)), isActive: r.active, options: parseOpts(r.options),
      }))
      return isNew ? adminApi.createProduct(b, vs) : adminApi.updateProduct(id!, b, vs)
    },
    onSuccess: (p) => {
      setErr(''); void qc.invalidateQueries({ queryKey: ['adm-products'] }); void qc.invalidateQueries({ queryKey: ['adm-product'] })
      if (isNew) nav(`/admin/products/${p.id}`, { replace: true }); else setSaved(true)
    },
    onError: (e) => { setErr(messageOf(e)); setSaved(false) },
  })

  const upload = useMutation({
    mutationFn: (f: File) => adminApi.uploadImage(id!, f),
    onSuccess: (p) => { setErr(''); setImages(p.images); void qc.invalidateQueries({ queryKey: ['adm-products'] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  const delImg = useMutation({
    mutationFn: (u: string) => adminApi.deleteImage(id!, u),
    onSuccess: (p) => { setErr(''); setImages(p.images); void qc.invalidateQueries({ queryKey: ['adm-products'] }) },
    onError: (e) => setErr(messageOf(e)),
  })
  const pick = (e: ChangeEvent<HTMLInputElement>) => {
    const f = e.target.files?.[0]; e.target.value = ''
    if (!f) return
    if (!['image/jpeg', 'image/png', 'image/webp'].includes(f.type)) return setErr(t('Подходят только JPEG, PNG или WebP'))
    if (f.size > 5 * 1024 * 1024) return setErr(t('Файл больше 5 МБ'))
    upload.mutate(f)
  }

  const submit = (e: FormEvent) => {
    e.preventDefault(); setSaved(false)
    const v = validate()
    if (v) return setErr(v)
    setErr(''); save.mutate()
  }

  if (!isNew && prod.isPending) return <Skeleton variant="form" />
  if (!isNew && prod.isError) return <p role="alert" className="form-error">{messageOf(prod.error)}</p>

  return (
    <>
      <div className="adm-head">
        <h1>{isNew ? t('Новый товар') : t('Редактирование товара')}</h1>
        <Link to="/admin/products" className="acc-link">{t('← К списку')}</Link>
      </div>
      <form className="adm-form" onSubmit={submit} noValidate aria-label={t('Карточка товара')}>
        <section className="adm-panel">
          <h2>{t('Основное')}</h2>
          <Input label={t('Название')} value={name} onChange={(e) => { setName(e.target.value); if (!slugTouched) setSlug(slugify(e.target.value)) }} />
          <Input label={t('Адрес страницы (slug)')} value={slug} onChange={(e) => { setSlug(e.target.value); setSlugTouched(true) }} />
          <div className="field">
            <label htmlFor="pcat">{t('Категория')}</label>
            <Select id="pcat" value={categoryId} onChange={(e) => setCategoryId(e.target.value)}>
              <option value="">{t('Выберите…')}</option>
              {cats.data?.map((c) => <option key={c.id} value={c.id}>{c.parentId ? '— ' : ''}{c.name}</option>)}
            </Select>
          </div>
          <div className="field">
            <label htmlFor="pbrand">{t('Бренд')}</label>
            <Select id="pbrand" value={brandId} onChange={(e) => setBrandId(e.target.value)}>
              <option value="">{t('Без бренда')}</option>
              {brands.data?.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}
            </Select>
          </div>
          <div className="field">
            <label htmlFor="pstatus">{t('Статус')}</label>
            <Select id="pstatus" value={status} onChange={(e) => setStatus(e.target.value as AdminProduct['status'])}>
              <option value="Draft">{t('Черновик')}</option><option value="Published">{t('Опубликован')}</option><option value="Hidden">{t('Скрыт')}</option>
            </Select>
          </div>
          <div className="field">
            <label htmlFor="pdesc">{t('Описание')}</label>
            <textarea id="pdesc" rows={5} value={description} onChange={(e) => setDescription(e.target.value)} />
          </div>
          <Input label={t('Гарантия, месяцев')} inputMode="numeric" value={warranty} onChange={(e) => setWarranty(e.target.value)} />
          <div className="field">
            <label htmlFor="ppack">{t('Комплектация (по одному пункту в строке)')}</label>
            <textarea id="ppack" rows={3} value={pack} onChange={(e) => setPack(e.target.value)} />
          </div>
        </section>

        {defs.data && defs.data.length > 0 && (
          <section className="adm-panel">
            <h2>{t('Характеристики')}</h2>
            {defs.data.map((d) => (
              <div className="field" key={d.id}>
                <label htmlFor={`attr-${d.code}`}>{d.name}{d.unit ? `, ${d.unit}` : ''}</label>
                {d.options.length > 0 ? (
                  <Select id={`attr-${d.code}`} value={attrs[d.code] ?? ''} onChange={(e) => setAttrs({ ...attrs, [d.code]: e.target.value })}>
                    <option value="">—</option>
                    {d.options.map((o) => <option key={o} value={o}>{o}</option>)}
                  </Select>
                ) : (
                  <input id={`attr-${d.code}`} value={attrs[d.code] ?? ''} onChange={(e) => setAttrs({ ...attrs, [d.code]: e.target.value })} />
                )}
              </div>
            ))}
          </section>
        )}

        <section className="adm-panel">
          <h2>{t('Варианты и цены')}</h2>
          {rows.map((r, i) => (
            <fieldset key={r.key} className="adm-variant">
              <legend>{t('Вариант {n}', { n: i + 1 })}</legend>
              <Input label={t('Артикул (SKU)')} value={r.sku} onChange={(e) => setRow(r.key, { sku: e.target.value })} />
              <Input label={t('Название варианта')} value={r.name} onChange={(e) => setRow(r.key, { name: e.target.value })} />
              <Input label={t('Цена, сом.')} inputMode="decimal" value={r.price} onChange={(e) => setRow(r.key, { price: e.target.value })} />
              <Input label={t('Старая цена (необязательно)')} inputMode="decimal" value={r.oldPrice} onChange={(e) => setRow(r.key, { oldPrice: e.target.value })} />
              <Input label={t('Вес, г')} inputMode="numeric" value={r.weight} onChange={(e) => setRow(r.key, { weight: e.target.value })} />
              {!r.id && <Input label={t('Начальный остаток')} inputMode="numeric" value={r.qty} onChange={(e) => setRow(r.key, { qty: e.target.value })} />}
              <Input label={t('Опции (Цвет: Чёрный; Память: 128 ГБ)')} value={r.options} onChange={(e) => setRow(r.key, { options: e.target.value })} />
              {r.id && <label className="co-choice"><input type="checkbox" checked={r.active} onChange={(e) => setRow(r.key, { active: e.target.checked })} />{' '}{t('Вариант активен')}</label>}
              {!r.id && rows.length > 1 && <button type="button" className="adm-linkbtn" onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>{t('Убрать вариант')}</button>}
            </fieldset>
          ))}
          <div><Button variant="secondary" onClick={() => setRows([...rows, blank()])}>{t('Добавить вариант')}</Button></div>
        </section>

        <section className="adm-panel">
          <h2>{t('Фото')}</h2>
          {isNew ? <p className="adm-muted">{t('Фото можно загрузить после первого сохранения товара.')}</p> : (
            <>
              <div className="adm-photos big">
                {images.map((u) => (
                  <figure key={u}>
                    <img src={u} alt={t('Фото товара')} loading="lazy" />
                    <button type="button" className="adm-linkbtn" disabled={delImg.isPending} onClick={() => delImg.mutate(u)}>{t('Удалить')}</button>
                  </figure>
                ))}
                {images.length === 0 && <Empty icon="box">{t('Фото пока нет.')}</Empty>}
              </div>
              <label className="btn btn-secondary adm-upload">
                {upload.isPending ? t('Загрузка…') : t('Загрузить фото')}
                <input type="file" accept="image/jpeg,image/png,image/webp" aria-label={t('Загрузить фото')} onChange={pick} hidden />
              </label>
              <p className="adm-muted">{t('JPEG, PNG или WebP, до 5 МБ.')}</p>
            </>
          )}
        </section>

        {err && <p role="alert" className="form-error">{err}</p>}
        {saved && <p role="status" className="adm-muted">{t('Сохранено.')}</p>}
        <div className="acc-actions"><Button type="submit" aria-busy={save.isPending} disabled={save.isPending}>{isNew ? t('Создать товар') : t('Сохранить')}</Button></div>
      </form>
    </>
  )
}
