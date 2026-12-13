import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { ProductCard } from '@/features/catalog/ProductCard'
import { shopperApi, toListItem, type Banner } from './shopperApi'
import './shopper.css'

function BannerLink({ b }: { b: Banner }) {
  const inner = <><img src={b.imageUrl} alt="" loading="lazy" /><span>{b.title}</span></>
  // Внутренние адреса открываем без перезагрузки; чужие схемы (javascript: и т. п.) не открываем вовсе.
  if (b.linkUrl && b.linkUrl.startsWith('/') && !b.linkUrl.startsWith('//')) return <Link className="bnr" to={b.linkUrl}>{inner}</Link>
  if (b.linkUrl && /^https?:\/\//i.test(b.linkUrl)) return <a className="bnr" href={b.linkUrl} target="_blank" rel="noreferrer">{inner}</a>
  return <div className="bnr">{inner}</div>
}

/** Баннеры и подборки из панели админа на главной покупателя. */
export function Showcase() {
  const banners = useQuery({ queryKey: ['store-banners'], queryFn: shopperApi.banners, retry: false, staleTime: 120_000 })
  const collections = useQuery({ queryKey: ['store-collections'], queryFn: shopperApi.collections, retry: false, staleTime: 120_000 })
  const list = Array.isArray(banners.data) ? banners.data : []
  const sets = (Array.isArray(collections.data) ? collections.data : []).filter((c) => c.products?.length > 0)
  return (
    <>
      {list.length > 0 && <section className="container sect bnr-row">{list.map((b) => <BannerLink key={b.id} b={b} />)}</section>}
      {sets.map((c) => (
        <section key={c.slug} className="container sect" aria-label={c.title}>
          <div className="sect-head"><h2>{c.title}</h2>{c.description && <span className="muted">{c.description}</span>}</div>
          <div className="grid-products">{c.products.map((p) => <ProductCard key={p.productId} p={toListItem(p)} />)}</div>
        </section>
      ))}
    </>
  )
}
