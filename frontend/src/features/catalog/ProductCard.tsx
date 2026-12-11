import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { productApi } from '@/features/product/productApi'
import { discountPercent, money } from '@/shared/lib/format'
import { stockImage } from '@/shared/lib/stockImage'
import type { ProductListItem } from './catalogApi'
import { Icon } from '@/features/admin/icons'
import './catalog.css'

export function ProductCard({ p }: { p: ProductListItem }) {
  const off = discountPercent(p.priceFrom, p.oldPriceFrom)
  const nav = useNavigate()
  const qc = useQueryClient()
  const [st, setSt] = useState<'idle' | 'busy' | 'done' | 'err'>('idle')
  const add = async () => {
    if (st === 'busy') return
    setSt('busy')
    try {
      const full = await productApi.get(p.slug)
      const ok = full.variants.filter((v) => v.inStock)
      if (ok.length !== 1) { nav(`/product/${p.slug}`); return }
      await productApi.addToCart(ok[0].id, 1)
      await qc.invalidateQueries({ queryKey: ['cart'] })
      setSt('done')
      setTimeout(() => setSt('idle'), 1800)
    } catch { setSt('err'); setTimeout(() => setSt('idle'), 2200) }
  }
  return (
    <article className="pc">
      <Link to={`/product/${p.slug}`} className="pc-link" aria-label={`Открыть ${p.name}`}>
        <div className="pc-img">
          {p.image ? <img src={p.image} alt={p.name} loading="lazy" /> : <img className="pc-stock" src={stockImage(p.name)} alt="" loading="lazy" />}
          {off > 0 && <span className="pc-off">−{off}%</span>}
        </div>
        <h3 className="pc-name">{p.name}</h3>
        <div className="pc-price">
          <strong>от {money(p.priceFrom)}</strong>
          {p.oldPriceFrom && off > 0 && <s>{money(p.oldPriceFrom)}</s>}
        </div>
        {!p.inStock && <span className="pc-out">Нет в наличии</span>}
      </Link>
      {p.inStock && (
        <button type="button" aria-label={`В корзину: ${p.name}`} className={`pc-add${st === 'done' ? ' ok' : ''}`} onClick={add} disabled={st === 'busy'}>
          {st === 'busy' ? 'Добавляем…' : st === 'done' ? <><Icon name="check" size={16} /> В корзине</> : st === 'err' ? 'Не удалось, ещё раз' : 'В корзину'}
        </button>
      )}
    </article>
  )
}
