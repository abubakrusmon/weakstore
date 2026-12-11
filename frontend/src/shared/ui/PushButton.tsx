import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { isSubscribed, pushKey, pushSupported, subscribe, unsubscribe } from '@/shared/lib/push'
import { useI18n } from '@/shared/i18n/I18n'
import { Button } from './Button'

/** Не показывается, если браузер не умеет push или на сервере не настроен VAPID-ключ. */
export function PushButton() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const supported = pushSupported()
  const key = useQuery({ queryKey: ['push-key'], queryFn: pushKey, enabled: supported, retry: false })
  const on = useQuery({ queryKey: ['push-on'], queryFn: isSubscribed, enabled: supported, retry: false })
  const [denied, setDenied] = useState(false)
  const publicKey = key.data?.publicKey
  const toggle = useMutation({
    mutationFn: async () => {
      if (on.data) await unsubscribe()
      else setDenied((await subscribe(publicKey!)) === 'denied')
    },
    onSettled: () => void qc.invalidateQueries({ queryKey: ['push-on'] }),
  })
  if (!supported || !publicKey) return null
  return (
    <div className="push-box">
      <Button variant="secondary" disabled={toggle.isPending} onClick={() => toggle.mutate()}>{on.data ? t('Выключить уведомления') : t('Включить уведомления')}</Button>
      {denied && <p role="alert" className="form-error">{t('Уведомления запрещены в настройках браузера.')}</p>}
      {toggle.isError && <p role="alert" className="form-error">{messageOf(toggle.error)}</p>}
    </div>
  )
}
