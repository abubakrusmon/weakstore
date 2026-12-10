import { ApiError } from '@/shared/api/client'

export const messageOf = (e: unknown): string =>
  e instanceof ApiError ? e.message : 'Не удалось выполнить запрос. Проверьте соединение.'
