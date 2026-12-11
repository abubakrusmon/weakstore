import { translate } from '@/shared/i18n/I18n'
import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { fetchAvatar, removeAvatar, uploadAvatar } from './avatar'

/** Фото текущего пользователя и действия с ним (меню профиля и страница профиля на телефоне). */
export function useAvatar() {
  const { user } = useAuth()
  const qc = useQueryClient()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const query = useQuery({ queryKey: ['avatar', user?.id], queryFn: fetchAvatar, enabled: !!user, retry: false, staleTime: Infinity })
  const change = async (fn: () => Promise<void>) => {
    setBusy(true); setError('')
    try { await fn(); await qc.invalidateQueries({ queryKey: ['avatar', user?.id] }) }
    catch (e) { setError(e instanceof Error ? e.message : translate('Ошибка')) }
    finally { setBusy(false) }
  }
  return {
    photo: query.data ?? null,
    initial: (user?.name?.trim()[0] ?? '?').toUpperCase(),
    error, busy,
    upload: (f: File) => change(() => uploadAvatar(f)),
    remove: () => change(removeAvatar),
  }
}
