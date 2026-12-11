import { api } from '@/shared/api/client'
import type { User } from '@/shared/api/types'

export const accountApi = {
  updateProfile: (name: string, email: string | null) => api<User>('/account/profile', { method: 'PUT', body: { name, email } }),
  changePassword: (currentPassword: string, newPassword: string) =>
    api('/auth/change-password', { method: 'POST', body: { currentPassword, newPassword } }),
}
