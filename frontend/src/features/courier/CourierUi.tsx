import { Button } from '@/shared/ui/Button'
import { messageOf } from '@/features/auth/errors'
import { ApiError } from '@/shared/api/client'
import { useI18n } from '@/shared/i18n/I18n'

export function Loading() {
  const { t } = useI18n()
  return <p className="cr-muted" role="status">{t('Загрузка…')}</p>
}

export function LoadError({ error, onRetry }: { error: unknown; onRetry: () => void }) {
  const { t } = useI18n()
  return (
    <div className="cr-fail">
      <p className="cr-err" role="alert">{error instanceof ApiError ? messageOf(error) : t(messageOf(error))}</p>
      <Button variant="secondary" full onClick={onRetry}>{t('Повторить')}</Button>
    </div>
  )
}
