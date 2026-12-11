import { useRef, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { messageOf } from '@/features/auth/errors'
import { courierApi, PHOTO_MAX_PER_ORDER, photoProblem, type CourierOrder } from './courierApi'
import { compressImage } from '@/shared/lib/compressImage'
import { useI18n } from '@/shared/i18n/I18n'

// Сервер принимает фото, пока заказ в работе, и в течение суток после завершения.
const allowed = ['PickedUp', 'OnTheWay', 'Delivered', 'PartiallyDelivered', 'NotDelivered']

export function DeliveryPhoto({ order }: { order: CourierOrder }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const input = useRef<HTMLInputElement>(null)
  const [problem, setProblem] = useState('')
  const [preparing, setPreparing] = useState(false)
  const upload = useMutation({
    mutationFn: (file: File) => courierApi.photo(order.id, file),
    networkMode: 'always',
    onSuccess: () => qc.invalidateQueries({ queryKey: ['courier', 'order', order.id] }),
  })

  if (!allowed.includes(order.status)) return null
  const count = order.photoCount ?? 0

  const pick = async (original: File | undefined) => {
    if (!original) return
    setPreparing(true)
    // Снимок с телефона легко больше лимита, поэтому сначала уменьшаем, потом проверяем.
    const file = await compressImage(original)
    setPreparing(false)
    const bad = photoProblem(file)
    setProblem(bad ?? '')
    upload.reset()
    if (!bad) upload.mutate(file)
  }

  return (
    <section className="cr-box" aria-label={t('Фото вручения')}>
      <h2>{t('Фото вручения')}</h2>
      <p className="cr-muted" role="status"><span key={count} className="cr-bump">{t('Приложено фото: {n} из {max}', { n: count, max: PHOTO_MAX_PER_ORDER })}</span></p>
      <input ref={input} className="cr-file" type="file" accept="image/*" capture="environment" aria-label={t('Файл фото вручения')} tabIndex={-1}
        onChange={(e) => { void pick(e.target.files?.[0]); e.target.value = '' }} />
      <Button variant="secondary" full disabled={preparing || upload.isPending || count >= PHOTO_MAX_PER_ORDER} onClick={() => input.current?.click()}>
        {preparing || upload.isPending ? t('Загружаем…') : t('Сфотографировать')}
      </Button>
      {(problem || upload.isError) && <p className="cr-err" role="alert">{problem ? t(problem) : messageOf(upload.error)}</p>}
    </section>
  )
}
