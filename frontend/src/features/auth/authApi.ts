import { api, guestToken } from '@/shared/api/client'
import type { AuthResponse, EmailCodeSent, EnableTwoFactorResult, Me, OtpSent, TwoFactorSetup, User } from '@/shared/api/types'

const g = () => guestToken.get() ?? undefined

export const authApi = {
  login: (login: string, password: string) =>
    api<AuthResponse>('/auth/login', { method: 'POST', auth: false, body: { login, password, guestToken: g() } }),
  register: (b: { name: string; email?: string; phone?: string; password: string }) =>
    api<AuthResponse>('/auth/register', { method: 'POST', auth: false, body: { ...b, guestToken: g() } }),
  sendOtp: (phone: string) => api<OtpSent>('/auth/otp/send', { method: 'POST', auth: false, body: { phone } }),
  verifyOtp: (phone: string, code: string) =>
    api<AuthResponse>('/auth/otp/verify', { method: 'POST', auth: false, body: { phone, code, guestToken: g() } }),
  verifyTwoFactor: (challengeToken: string, code: string) =>
    api<AuthResponse>('/auth/2fa/verify', { method: 'POST', auth: false, body: { challengeToken, code } }),
  setupTwoFactor: () => api<TwoFactorSetup>('/auth/2fa/setup', { method: 'POST' }),
  enableTwoFactor: (code: string) => api<EnableTwoFactorResult>('/auth/2fa/enable', { method: 'POST', body: { code } }),
  sendEmailCode: () => api<EmailCodeSent>('/auth/email/send-code', { method: 'POST', body: {} }),
  confirmEmail: (code: string) => api<User>('/auth/email/confirm', { method: 'POST', body: { code } }),
  me: () => api<Me>('/auth/me'),
  changePassword: (currentPassword: string, newPassword: string) =>
    api('/auth/change-password', { method: 'POST', body: { currentPassword, newPassword } }),
  logout: () => api('/auth/logout', { method: 'POST', auth: false, body: {} }),
  forgot: (email: string) => api('/auth/password/forgot', { method: 'POST', auth: false, body: { email } }),
  verifyResetCode: (email: string, code: string) => api('/auth/password/verify-code', { method: 'POST', auth: false, body: { email, code } }),
  reset: (email: string, code: string, newPassword: string) =>
    api('/auth/password/reset', { method: 'POST', auth: false, body: { email, code, newPassword } }),
}
