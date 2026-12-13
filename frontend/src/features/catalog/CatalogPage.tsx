import { Fragment, useEffect, useRef, useState, type FormEvent } from 'react'
import { keepPreviousData, useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { useSearchParams } from 'react-router-dom'
import { plural } from '@/shared/lib/format'
import { catalogApi } from './catalogApi'
import { PAGE_SIZE, parseParams, sorts, toQuery, toSearchParams, type CatalogParams } from './catalogParams'
import { AdBanner } from './AdBanner'
import { adAfter } from './ads'
import { ProductCard } from './ProductCard'
import './catalog.css'
import './catalog-page.css'
import { useI18n } from '@/shared/i18n/I18n'

export function CatalogPage() {
  const { t } = useI18n()
  const [sp, setSp] = useSearchParams()
  const params = parseParams(sp)
  const [filtersOpen, setFiltersOpen] = useState(false)
  const [min, setMin] = useState(params.min)
  const [max, setMax] = useState(params.max)
  useEffect(() => { setMin(params.min); setMax(params.max) }, [params.min, params.max])

  const change = (patch: Partial<CatalogParams>) => setSp(toSearchParams({ ...params, page: 1, ...patch }), { preventScrollReset: true })

  const cats = useQuery({ queryKey: ['categories'], queryFn: catalogApi.categories })
  // Бесконечная лента: следующая порция подгружается, когда до конца списка остаётся немного.
  const list = useInfiniteQuery({
    queryKey: ['products', 'feed', params],
    queryFn: ({ pageParam }) => catalogApi.products({ ...toQuery(params), page: pageParam }),
    initialPageParam: 1,
    getNextPageParam: (last) => (last.page * (last.pageSize || PAGE_SIZE) < last.total ? last.page + 1 : undefined),
    placeholderData: keepPreviousData,
  })
  const items = list.data?.pages.flatMap((p) => p.items) ?? []
  const total = list.data?.pages[0]?.total ?? 0

  const end = useRef<HTMLDivElement>(null)
  const { hasNextPage, isFetchingNextPage, isError, fetchNextPage } = list
  useEffect(() => {
    const el = end.current
    if (!el || !hasNextPage || isFetchingNextPage || isError || typeof IntersectionObserver !== 'function') return
    const io = new IntersectionObserver((e) => { if (e.some((x) => x.isIntersecting)) void fetchNextPage() }, { rootMargin: '600px 0px' })
    io.observe(el)
    return () => io.disconnect()
  }, [hasNextPage, isFetchingNextPage, isError, fetchNextPage, items.length])

  const topCats = (cats.data ?? []).filter((c) => !c.parentId)
  const current = cats.data?.find((c) => c.slug === params.cat)
  const title = params.q ? t('Поиск: {q}', { q: params.q }) : current ? current.name : t('Каталог')
  const hasFilters = !!(params.min || params.max || params.stock)

  const applyPrice = (e: FormEvent) => { e.preventDefault(); change({ min: min.replace(/\D/g, ''), max: max.replace(/\D/g, '') }) }
  const reset = () => setSp(toSearchParams({ cat: params.cat, q: params.q, sort: params.sort }), { preventScrollReset: true })

  const filters = (
    <form className="filters" onSubmit={applyPrice} aria-label={t('Фильтры')}>
      <fieldset>
        <legend>{t('Цена, сомони')}</legend>
        <div className="price-row">
          <label><span className="sr">{t('Цена от')}</span><input inputMode="numeric" placeholder={t('от')} value={min} onChange={(e) => setMin(e.target.value)} /></label>
          <label><span className="sr">{t('Цена до')}</span><input inputMode="numeric" placeholder={t('до')} value={max} onChange={(e) => setMax(e.target.value)} /></label>
        </div>
        <button type="submit" className="btn btn-secondary btn-full">{t('Применить')}</button>
      </fieldset>
      <label className="check">
        <input type="checkbox" checked={params.stock} onChange={(e) => change({ stock: e.target.checked })} />
        <span>{t('Только в наличии')}</span>
      </label>
      {hasFilters && <button type="button" className="reset" onClick={reset}>{t('Сбросить фильтры')}</button>}
    </form>
  )

  return (
    <section className="container catalog">
      <header className="cat-head">
        <h1>{title}</h1>
        {list.data && <p className="muted" aria-live="polite">{plural(total, t('товар'), t('товара'), t('товаров'))}</p>}
      </header>

      <div className="chips" role="group" aria-label={t('Категории')}>
        <button type="button" className="chip" aria-pressed={!params.cat} onClick={() => change({ cat: '' })}>{t('Все')}</button>
        {topCats.map((c) => (
          <button key={c.id} type="button" className="chip" aria-pressed={params.cat === c.slug} onClick={() => change({ cat: c.slug })}>{c.name}</button>
        ))}
      </div>

      <div className="toolbar">
        <button type="button" className="btn btn-secondary filters-toggle" aria-expanded={filtersOpen} onClick={() => setFiltersOpen(!filtersOpen)}>
          {t('Фильтры')}{hasFilters ? ' •' : ''}
        </button>
        <div className="chips" role="group" aria-label={t('Сортировка')}>
          {sorts.map((s) => (
            <button key={s.key} type="button" className="chip" aria-pressed={params.sort === s.key} onClick={() => change({ sort: s.key })}>{t(s.label)}</button>
          ))}
        </div>
      </div>

      <div className="cat-layout">
        <aside className={`side${filtersOpen ? ' open' : ''}`}>{filters}</aside>
        <div className="cat-main" aria-busy={list.isFetching}>
          {list.isError && <p role="alert" className="muted">{t('Не удалось загрузить товары. Попробуйте обновить страницу.')}</p>}
          {list.data && items.length === 0 && (
            <div className="empty" role="status">
              <p>{t('Ничего не найдено. Попробуйте изменить запрос или сбросить фильтры.')}</p>
              {(hasFilters || params.q) && <button type="button" className="btn btn-secondary" onClick={() => setSp(toSearchParams({ cat: params.cat }), { preventScrollReset: true })}>{t('Сбросить всё')}</button>}
            </div>
          )}
          <div className="grid-products">
            {items.map((p, i) => {
              const ad = adAfter(i)
              return <Fragment key={p.id}><ProductCard p={p} />{ad && <AdBanner ad={ad} />}</Fragment>
            })}
          </div>
          {items.length > 0 && (
            <div className="feed-end" ref={end}>
              {hasNextPage
                ? <button type="button" className="btn btn-secondary" disabled={isFetchingNextPage} onClick={() => void fetchNextPage()}>{isFetchingNextPage ? t('Загружаем…') : t('Показать ещё')}</button>
                : <span>{t('Это все товары')}</span>}
            </div>
          )}
        </div>
      </div>
    </section>
  )
}
