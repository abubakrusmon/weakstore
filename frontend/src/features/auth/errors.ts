import { ApiError } from '@/shared/api/client'
import { translate } from '@/shared/i18n/I18n'

export const messageOf = (e: unknown): string =>
  e instanceof ApiError ? translate(e.message) : translate('Не удалось выполнить запрос. Проверьте соединение.')
