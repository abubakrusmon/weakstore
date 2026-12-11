export type UserType = 'Customer' | 'Courier' | 'Admin' | 'SuperAdmin'

export interface User {
  id: string
  name: string
  email: string | null
  phone: string | null
  type: UserType
  mustChangePassword: boolean
  twoFactorEnabled: boolean
  emailConfirmed?: boolean
}

export interface AuthResponse {
  accessToken: string | null
  accessTokenExpiresAt: string | null
  refreshToken: string | null
  user: User | null
  requiresTwoFactor: boolean
  challengeToken: string | null
  twoFactorSetupRequired: boolean
  /** Сотрудник вошёл с временным паролем. */
  mustChangePassword?: boolean
}

export interface Me { user: User; permissions: string[]; mustChangePassword?: boolean }
export interface EmailCodeSent { email: string; resendAfterSeconds: number; expiresInSeconds: number }
export interface OtpSent { resendAfterSeconds: number; expiresInSeconds: number }
export interface TwoFactorSetup { secret: string; otpAuthUri: string }
export interface EnableTwoFactorResult { recoveryCodes: string[]; auth: AuthResponse }
