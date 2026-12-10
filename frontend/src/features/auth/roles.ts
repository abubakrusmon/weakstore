import type { UserType } from '@/shared/api/types'

export const homeFor = (t: UserType): string =>
  ({ Customer: '/', Courier: '/courier', Admin: '/admin', SuperAdmin: '/admin' })[t]

export const isStaff = (t: UserType) => t !== 'Customer'

/** Нормализация телефона для отправки: оставляем + и цифры. */
export const cleanPhone = (v: string) => v.replace(/[^\d+]/g, '')

export const looksLikePhone = (v: string) => /^\+?\d[\d\s()-]{8,}$/.test(v.trim())

/** Телефон Таджикистана: +992 и ровно 9 цифр. */
export const tjPhone = (digits: string) => '+992' + digits
export const isTjDigits = (v: string) => /^\d{9}$/.test(v)
