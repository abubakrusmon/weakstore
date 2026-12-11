import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { cartApi, type AddressInput, type SavedAddress } from '@/features/cart/cartApi'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { Skeleton } from '@/shared/ui/Skeleton'
import { useI18n } from '@/shared/i18n/I18n'

const empty: AddressInput = { text: '', lat: null, lng: null, entrance: null, floor: null, apartment: null, intercom: null, comment: null, isDefault: false }
const toInput = (a: SavedAddress): AddressInput => ({
  text: a.text, lat: a.lat, lng: a.lng, entrance: a.entrance ?? null, floor: a.floor ?? null, apartment: a.apartment ?? null,
  intercom: a.intercom ?? null, comment: a.comment ?? null, isDefault: a.isDefault,
})
const nul = (v: string) => v.trim() || null

export function AddressesPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['addresses'], queryFn: cartApi.addresses, retry: false })
  const [editing, setEditing] = useState<{ id: string | null; form: AddressInput } | null>(null)
  const [err, setErr] = useState('')
  const refresh = () => qc.invalidateQueries({ queryKey: ['addresses'] })
  const onError = (e: unknown) => setErr(messageOf(e))

  const save = useMutation({
    mutationFn: (v: { id: string | null; form: AddressInput }) => v.id ? cartApi.updateAddress(v.id, v.form) : cartApi.createAddress(v.form),
    onSuccess: () => { setEditing(null); setErr(''); void refresh() }, onError,
  })
  const makeDefault = useMutation({ mutationFn: cartApi.setDefaultAddress, onSuccess: () => void refresh(), onError })
  const remove = useMutation({ mutationFn: cartApi.deleteAddress, onSuccess: () => void refresh(), onError })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!editing) return
    if (!editing.form.text.trim()) { setErr(t('Укажите адрес')); return }
    setErr(''); save.mutate({ id: editing.id, form: { ...editing.form, text: editing.form.text.trim() } })
  }
  const set = (k: keyof AddressInput, v: string) => setEditing((s) => s && { ...s, form: { ...s.form, [k]: k === 'text' ? v : nul(v) } })

  if (q.isPending) return <Skeleton variant="list" />
  if (q.isError) return <p role="alert" className="form-error">{messageOf(q.error)}</p>
  const f = editing?.form

  return (
    <>
      {q.data.length === 0 && !editing && <p>{t('Сохранённых адресов нет.')}</p>}
      <ul className="acc-list" aria-label={t('Мои адреса')}>
        {q.data.map((a) => (
          <li key={a.id} className="acc-card">
            <div>
              <strong>{a.text}</strong> {a.isDefault && <span className="acc-badge">{t('Основной')}</span>}
              <div className="acc-sub">{[a.apartment && t('кв. {v}', { v: a.apartment }), a.entrance && t('подъезд {v}', { v: a.entrance }), a.floor && t('этаж {v}', { v: a.floor })].filter(Boolean).join(', ')}</div>
            </div>
            <div className="acc-row-actions">
              {!a.isDefault && <button type="button" onClick={() => makeDefault.mutate(a.id)}>{t('Сделать основным')}</button>}
              <button type="button" onClick={() => setEditing({ id: a.id, form: toInput(a) })}>{t('Изменить')}</button>
              <button type="button" onClick={() => { if (window.confirm(t('Удалить адрес?'))) remove.mutate(a.id) }}>{t('Удалить')}</button>
            </div>
          </li>
        ))}
      </ul>
      {err && <p role="alert" className="form-error">{err}</p>}
      {!editing && <Button onClick={() => setEditing({ id: null, form: { ...empty, isDefault: q.data.length === 0 } })}>{t('Добавить адрес')}</Button>}
      {editing && f && (
        <form className="acc-form" onSubmit={submit} noValidate aria-label={t('Форма адреса')}>
          <Input label={t('Адрес')} value={f.text} onChange={(e) => set('text', e.target.value)} autoComplete="street-address" />
          <div className="acc-grid">
            <Input label={t('Квартира')} value={f.apartment ?? ''} onChange={(e) => set('apartment', e.target.value)} />
            <Input label={t('Подъезд')} value={f.entrance ?? ''} onChange={(e) => set('entrance', e.target.value)} />
            <Input label={t('Этаж')} value={f.floor ?? ''} onChange={(e) => set('floor', e.target.value)} />
            <Input label={t('Домофон')} value={f.intercom ?? ''} onChange={(e) => set('intercom', e.target.value)} />
          </div>
          <Input label={t('Комментарий')} value={f.comment ?? ''} onChange={(e) => set('comment', e.target.value)} />
          <label className="co-choice"><input type="checkbox" checked={f.isDefault} onChange={(e) => setEditing({ ...editing, form: { ...f, isDefault: e.target.checked } })} /> {t('Основной адрес')}</label>
          <div className="acc-actions">
            <Button type="submit" disabled={save.isPending}>{t('Сохранить')}</Button>
            <Button variant="secondary" onClick={() => { setEditing(null); setErr('') }}>{t('Отмена')}</Button>
          </div>
        </form>
      )}
    </>
  )
}
