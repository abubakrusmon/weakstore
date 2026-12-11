import { useQuery } from '@tanstack/react-query'
import { useParams } from 'react-router-dom'
import { api, ApiError } from '@/shared/api/client'
import { messageOf } from '@/features/auth/errors'
import { useI18n } from '@/shared/i18n/I18n'
import { SafeText } from './SafeText'
import { Skeleton } from '@/shared/ui/Skeleton'
import './info.css'

export interface StorePage { slug: string; title: string; body: string; updatedAt: string }

export function StaticPage() {
  const { slug = '' } = useParams()
  const { t } = useI18n()
  const q = useQuery({ queryKey: ['store-page', slug], queryFn: () => api<StorePage>(`/store/pages/${encodeURIComponent(slug)}`, { optional: true }), retry: false })
  const missing = q.error instanceof ApiError && q.error.status === 404
  return (
    <article className="container static-page">
      {q.isPending && <Skeleton variant="list" />}
      {q.isError && <p role="alert" className="form-error">{missing ? t('Страница не найдена') : messageOf(q.error)}</p>}
      {q.data && <><h1>{q.data.title}</h1><SafeText text={q.data.body} /></>}
    </article>
  )
}
