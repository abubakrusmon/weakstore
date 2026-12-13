import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { ProductCard } from '@/features/catalog/ProductCard'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'
import { shopperApi, toListItem } from './shopperApi'
import './shopper.css'

export function FavoritesPage() {
  const { t } = useI18n()
  const { user } = useAuth()
  const q = useQuery({ queryKey: ['favorites', user?.id], queryFn: shopperApi.favorites, retry: false })
  return (
    <section className="container shopper">
      <h1>{t('Избранное')}</h1>
      {q.isPending && <Skeleton variant="cards" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.length === 0 ? (
        <Empty icon="heart">{t('Здесь пока пусто. Нажмите на сердечко у товара.')} <Link to="/catalog">{t('Открыть каталог')}</Link></Empty>
      ) : (
        <div className="grid-products">
          {q.data.map((f) => (
            <div key={f.product.productId} className="fav-cell">
              {f.priceDropped && <span className="pill ok">{t('Цена снизилась')}</span>}
              <ProductCard p={toListItem(f.product)} />
            </div>
          ))}
        </div>
      ))}
    </section>
  )
}
