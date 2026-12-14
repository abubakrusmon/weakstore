import { useState, type FormEvent } from 'react'
import { useMutation } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { adminApi, type AdminOrder } from './adminApi'
import { FormError } from './ui'

/** Исправить получателя и адрес, пока курьер не забрал заказ. */
export function OrderContactForm({ order, onSaved }: { order: AdminOrder; onSaved: (o: AdminOrder) => void }) {
  const { t } = useI18n()
  const [open, setOpen] = useState(false)
  const [name, setName] = useState('')
  const [phone, setPhone] = useState('')
  const [address, setAddress] = useState('')
  const [comment, setComment] = useState('')
  const save = useMutation({
    mutationFn: () => adminApi.editContact(order.id, {
      contactName: name.trim(), contactPhone: phone.trim(), addressText: address.trim() || null, comment: comment.trim() || null,
    }),
    onSuccess: (o) => { onSaved(o); setOpen(false) },
  })

  const start = () => {
    setName(order.contactName)
    setPhone(order.contactPhone)
    setAddress(order.addressText ?? '')
    setComment(order.comment ?? '')
    save.reset()
    setOpen(true)
  }
  if (!open) return <button type="button" className="adm-linkbtn" onClick={start}>{t('Изменить получателя')}</button>

  return (
    <form className="adm-form" onSubmit={(e: FormEvent) => { e.preventDefault(); save.mutate() }}>
      <Input label={t('Имя')} required value={name} onChange={(e) => setName(e.target.value)} />
      <Input label={t('Телефон')} required type="tel" value={phone} onChange={(e) => setPhone(e.target.value)} />
      {order.deliveryType === 'Courier' && <Input label={t('Адрес')} required value={address} onChange={(e) => setAddress(e.target.value)} />}
      <Input label={t('Комментарий')} value={comment} onChange={(e) => setComment(e.target.value)} />
      <FormError text={save.isError ? messageOf(save.error) : ''} />
      <div className="adm-inline">
        <Button type="submit" disabled={save.isPending}>{t('Сохранить')}</Button>
        <Button variant="secondary" onClick={() => setOpen(false)}>{t('Отмена')}</Button>
      </div>
    </form>
  )
}
