import { useEffect, useMemo, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ApiError } from '@/shared/api/client'
import { Button } from '@/shared/ui/Button'
import { discountPercent, money, plural } from '@/shared/lib/format'
import { ProductCard } from '@/features/catalog/ProductCard'
import { Gallery } from './Gallery'
import { NotifyForm } from './NotifyForm'
import { Reviews } from './Reviews'
import { productApi } from './productApi'
import { catalogApi } from '@/features/catalog/catalogApi'
import { defaultVariant, matchVariant, optionLabel, selectOption, valueInStock, warrantyText, type Selection } from './variantSelect'
import { Skeleton } from '@/shared/ui/Skeleton'
import './product.css'
import { useI18n } from '@/shared/i18n/I18n'
import { ProductActions } from '@/features/shopper/ProductActions'

export function ProductPage() {
  const { t } = useI18n()
  const { slug = '' } = useParams()
  const q = useQuery({ queryKey: ['product', slug], queryFn: () => productApi.get(slug), retry: false })
  const compat = useQuery({ queryKey: ['compat', slug], queryFn: () => productApi.compatibility(slug), enabled: q.isSuccess, retry: false })
  const product = q.data

  const [sel, setSel] = useState<Selection>({})
  const [variantId, setVariantId] = useState<string | null>(null)
  const [qty, setQty] = useState(1)

  // Начальный выбор — первый вариант в наличии; при смене товара сбрасываем.
  useEffect(() => {
    if (!product) return
    const v = defaultVariant(product.variants)
    setSel(v?.options ? { ...v.options } : {})
    setVariantId(v?.id ?? null)
    setQty(1)
  }, [product])

  // Рекомендации под описанием: другие товары из каталога.
  const more = useQuery({ queryKey: ['recommend'], queryFn: () => catalogApi.products({ pageSize: 12, inStockOnly: true }), retry: false })

  const groups = product?.optionGroups ?? []
  const variant = useMemo(() => {
    if (!product) return undefined
    return groups.length > 0 ? matchVariant(product.variants, sel) : product.variants.find((v) => v.id === variantId)
  }, [product, groups.length, sel, variantId])

  const qc = useQueryClient()
  const add = useMutation({
    mutationFn: () => productApi.addToCart(variant!.id, qty),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['cart'] }),
  })
  useEffect(() => { add.reset() }, [variant?.id, qty]) // eslint-disable-line react-hooks/exhaustive-deps

  if (q.isPending) return <section className="container pp-state"><Skeleton variant="list" /></section>
  if (q.isError || !product) {
    const notFound = q.error instanceof ApiError && q.error.status === 404
    return (
      <section className="container pp-state">
        <h1>{notFound ? t('Товар не найден') : t('Не удалось загрузить товар')}</h1>
        <p><Link to="/catalog">{t('Вернуться в каталог')}</Link></p>
      </section>
    )
  }

  const off = variant ? discountPercent(variant.price, variant.oldPrice) : 0
  const maxQty = variant ? Math.max(1, Math.min(variant.available, 10)) : 1
  const warranty = warrantyText(product.warrantyMonths ?? 0)
  const attrs = product.attributes ?? []
  const pack = product.packageContents ?? []
  const related = [...(compat.data?.accessories ?? []), ...(compat.data?.models ?? [])]
  const recommended = (more.data?.items ?? []).filter((p) => p.id !== product.id && !related.some((r) => r.id === p.id)).slice(0, 4)

  return (
    <article className="container pp">
      <nav className="pp-crumbs" aria-label={t('Навигация')}><Link to="/catalog">{t('Каталог')}</Link> / <span>{product.name}</span></nav>

      <div className="pp-top">
        <Gallery images={product.images} name={product.name} />

        <div className="pp-info">
          {product.brandName && <span className="pp-brand">{product.brandName}</span>}
          <h1>{product.name}</h1>

          {groups.length > 0 ? groups.map((g) => (
            <fieldset key={g.name} className="pp-opt">
              <legend>{optionLabel(g.name)}: <b>{sel[g.name]}</b></legend>
              <div className="pp-chips">
                {g.values.map((val) => (
                  <button key={val} type="button" aria-pressed={sel[g.name] === val}
                    className={`chip${sel[g.name] === val ? ' on' : ''}${valueInStock(product.variants, g.name, val) ? '' : ' out'}`}
                    onClick={() => setSel((s) => selectOption(product.variants, s, g.name, val))}>
                    {val}
                  </button>
                ))}
              </div>
            </fieldset>
          )) : product.variants.length > 1 && (
            <fieldset className="pp-opt">
              <legend>{t('Вариант')}</legend>
              <div className="pp-chips">
                {product.variants.map((v) => (
                  <button key={v.id} type="button" aria-pressed={variantId === v.id}
                    className={`chip${variantId === v.id ? ' on' : ''}${v.inStock ? '' : ' out'}`} onClick={() => setVariantId(v.id)}>
                    {v.name}
                  </button>
                ))}
              </div>
            </fieldset>
          )}

          {variant ? (
            <>
              <div className="pp-price">
                <strong>{money(variant.price)}</strong>
                {variant.oldPrice && off > 0 && <><s>{money(variant.oldPrice)}</s><span className="pp-off">−{off}%</span></>}
              </div>
              <p className={`pp-stock ${variant.inStock ? 'ok' : 'no'}`}>
                {variant.inStock ? `${t('В наличии')}: ${plural(variant.available, t('шт.'), t('шт.'), t('шт.'))}` : t('Нет в наличии')}
              </p>

              {variant.inStock ? (
                <div className="pp-buy">
                  <div className="qty" role="group" aria-label={t('Количество')}>
                    <button type="button" aria-label={t('Меньше')} disabled={qty <= 1} onClick={() => setQty((n) => n - 1)}>−</button>
                    <output aria-live="polite">{qty}</output>
                    <button type="button" aria-label={t('Больше')} disabled={qty >= maxQty} onClick={() => setQty((n) => n + 1)}>+</button>
                  </div>
                  <Button onClick={() => add.mutate()} disabled={add.isPending}>{t('В корзину')}</Button>
                </div>
              ) : <NotifyForm key={variant.id} variantId={variant.id} />}

              {add.isSuccess && <p className="pp-added" role="status">{t('Добавлено в корзину.')} <Link to="/cart">{t('Перейти в корзину')}</Link></p>}
              {add.isError && <p className="pp-err" role="alert">{add.error instanceof ApiError ? add.error.message : t('Не удалось добавить в корзину')}</p>}
            </>
          ) : <p className="pp-stock no">{t('Такой комбинации нет. Выберите другие опции.')}</p>}

          <ProductActions id={product.id} slug={product.slug} name={product.name} className="pa-page" />

          <ul className="pp-facts">
            {warranty && <li>{t('Гарантия:')} <b>{warranty}</b></li>}
            {variant && <li>{t('Артикул:')} <b>{variant.sku}</b></li>}
          </ul>
        </div>
      </div>

      {product.description && <section className="pp-sec"><h2>{t('Описание')}</h2><p>{product.description}</p></section>}

      {attrs.length > 0 && (
        <section className="pp-sec">
          <h2>{t('Характеристики')}</h2>
          <dl className="pp-specs">
            {attrs.map((a) => (
              <div key={a.code}><dt>{a.name}</dt><dd>{a.value === 'true' ? t('Да') : a.value === 'false' ? t('Нет') : a.value}{a.unit && a.value !== 'true' && a.value !== 'false' ? ` ${a.unit}` : ''}</dd></div>
            ))}
          </dl>
        </section>
      )}

      {pack.length > 0 && (
        <section className="pp-sec">
          <h2>{t('Комплектация')}</h2>
          <ul className="pp-pack">{pack.map((p) => <li key={p}>{p}</li>)}</ul>
        </section>
      )}

      {related.length > 0 && (
        <section className="pp-sec">
          <h2>{(compat.data?.accessories.length ?? 0) > 0 ? t('Подходящие аксессуары') : t('Подходит к моделям')}</h2>
          <div className="grid-products">{related.map((p) => <ProductCard key={p.id} p={p} />)}</div>
        </section>
      )}

      <Reviews slug={product.slug} />

      {recommended.length > 0 && (
        <section className="pp-sec">
          <h2>{t('Рекомендуем')}</h2>
          <div className="grid-products">{recommended.map((p) => <ProductCard key={p.id} p={p} />)}</div>
        </section>
      )}
    </article>
  )
}
