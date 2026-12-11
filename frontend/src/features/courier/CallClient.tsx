import { useEffect, useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { messageOf } from '@/features/auth/errors'
import { courierApi, dushanbeTime } from './courierApi'
import { useI18n } from '@/shared/i18n/I18n'

/** Звонок клиенту через подменный номер. Настоящий номер курьеру не приходит. */
export function CallClient({ orderId }: { orderId: string }) {
  const { t } = useI18n()
  const [now, setNow] = useState(() => Date.now())
  const call = useMutation({ mutationFn: () => courierApi.callNumber(orderId), networkMode: 'always', onSuccess: () => setNow(Date.now()) })
  const c = call.data
  const expiresAt = c ? new Date(c.expiresAt).getTime() : 0
  const expired = !!c && expiresAt <= now

  useEffect(() => {
    if (!expiresAt) return
    const id = window.setTimeout(() => setNow(Date.now()), Math.max(0, expiresAt - Date.now()))
    return () => window.clearTimeout(id)
  }, [expiresAt])

  return (
    <div className="cr-call">
      {c && !expired ? (
        <>
          <a className="btn btn-primary btn-full" aria-label={t('Позвонить по номеру {number}', { number: c.number }) + (c.extension ? t(', добавочный {ext}', { ext: c.extension }) : '')}
            href={`tel:${c.number}${c.extension ? ',' + c.extension : ''}`}
            onClick={(e) => { if (Date.now() >= expiresAt) { e.preventDefault(); setNow(Date.now()); call.mutate() } }}>
            {c.number}{c.extension && ` ${t('доб.')} ${c.extension}`}
          </a>
          <p className="cr-muted">{t('Номер действует до {time}.', { time: dushanbeTime(c.expiresAt) })}</p>
        </>
      ) : (
        <>
          {expired && <p className="cr-muted" role="status">{t('Срок номера истёк, запросите новый.')}</p>}
          <Button variant="secondary" full disabled={call.isPending} onClick={() => call.mutate()}>
            {call.isPending ? t('Получаем номер…') : t('Позвонить')}
          </Button>
        </>
      )}
      {call.isError && <p className="cr-err" role="alert">{messageOf(call.error)}</p>}
    </div>
  )
}
