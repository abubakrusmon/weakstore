import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { useI18n } from '@/shared/i18n/I18n'
import { Icon } from '@/features/admin/icons'
import { shopperApi } from './shopperApi'
import { useCompare } from './compareStore'
import './shopper.css'

/** Сердечко «в избранное» и кнопка «сравнить» — только для покупателя. */
export function ProductActions({ id, slug, name, className = '' }: { id: string; slug: string; name: string; className?: string }) {
  const { t } = useI18n()
  const { user } = useAuth()
  const qc = useQueryClient()
  const compare = useCompare()
  const customer = user?.type === 'Customer'
  const ids = useQuery({ queryKey: ['favorite-ids', user?.id], queryFn: shopperApi.favoriteIds, enabled: customer, retry: false, staleTime: 60_000 })
  const fav = Array.isArray(ids.data) && ids.data.includes(id)
  const m = useMutation({
    mutationFn: () => (fav ? shopperApi.removeFavorite(id) : shopperApi.addFavorite(id)),
    onSettled: () => { void qc.invalidateQueries({ queryKey: ['favorite-ids'] }); void qc.invalidateQueries({ queryKey: ['favorites'] }) },
  })
  if (!customer) return null
  const inCompare = compare.has(slug)
  return (
    <div className={`pa ${className}`}>
      <button type="button" className={fav ? 'pa-btn on' : 'pa-btn'} aria-pressed={fav} disabled={m.isPending}
        aria-label={fav ? t('Убрать из избранного: {n}', { n: name }) : t('В избранное: {n}', { n: name })} onClick={() => m.mutate()}>
        <Icon name="heart" size={20} />
      </button>
      <button type="button" className={inCompare ? 'pa-btn on' : 'pa-btn'} aria-pressed={inCompare}
        aria-label={inCompare ? t('Убрать из сравнения: {n}', { n: name }) : t('Сравнить: {n}', { n: name })} onClick={() => compare.toggle({ slug, name })}>
        <Icon name="compare" size={20} />
      </button>
    </div>
  )
}
