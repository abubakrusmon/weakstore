import { Select } from '@/shared/ui/Select'
import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { dateTime } from '@/shared/lib/format'
import { adminApi, promoTypeLabel, type Promo } from './adminApi'
import { useI18n } from '@/shared/i18n/I18n'
import { BonusSettings } from './BonusSettings'
import { Skeleton } from '@/shared/ui/Skeleton'
import { Empty } from '@/shared/ui/Empty'

export function PromoPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['adm-promo'], queryFn: adminApi.promos, retry: false })
  const [open, setOpen] = useState(false)
  const [code, setCode] = useState('')
  const [type, setType] = useState<Promo['type']>('Percent')
  const [value, setValue] = useState('')
  const [min, setMin] = useState('')
  const [limit, setLimit] = useState('')
  const [err, setErr] = useState('')
  const refresh = () => qc.invalidateQueries({ queryKey: ['adm-promo'] })
  const create = useMutation({
    mutationFn: () => adminApi.createPromo({
      code: code.trim().toUpperCase(), type, value: type === 'FreeDelivery' ? 0 : Number(value.replace(',', '.')), minOrderAmount: Number(min || 0),
      validFrom: null, validTo: null, usageLimit: limit ? Number(limit) : null,
    }),
    onSuccess: () => { setOpen(false); setCode(''); setValue(''); setMin(''); setLimit(''); setErr(''); void refresh() },
    onError: (e) => setErr(messageOf(e)),
  })
  const off = useMutation({ mutationFn: adminApi.deactivatePromo, onSuccess: () => void refresh(), onError: (e) => setErr(messageOf(e)) })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!code.trim()) { setErr(t('Укажите код')); return }
    if (type !== 'FreeDelivery' && !(Number(value.replace(',', '.')) > 0)) { setErr(t('Укажите размер скидки')); return }
    setErr(''); create.mutate()
  }

  return (
    <>
      <div className="adm-head"><h1>{t('Промокоды')}</h1>{!open && <Button onClick={() => setOpen(true)}>{t('Новый промокод')}</Button>}</div>
      {open && (
        <form className="acc-form" onSubmit={submit} noValidate aria-label={t('Новый промокод')}>
          <Input label={t('Код')} value={code} onChange={(e) => setCode(e.target.value)} />
          <div className="field">
            <label htmlFor="pt">{t('Тип')}</label>
            <Select id="pt" className="co-select" value={type} onChange={(e) => setType(e.target.value as Promo['type'])}>
              <option value="Percent">{t('Процент')}</option><option value="FixedAmount">{t('Фиксированная сумма')}</option><option value="FreeDelivery">{t('Бесплатная доставка')}</option>
            </Select>
          </div>
          {type !== 'FreeDelivery' && <Input label={type === 'Percent' ? t('Скидка, %') : t('Скидка, сом.')} inputMode="decimal" value={value} onChange={(e) => setValue(e.target.value)} />}
          <Input label={t('Минимальная сумма заказа')} inputMode="decimal" value={min} onChange={(e) => setMin(e.target.value)} />
          <Input label={t('Лимит использований')} inputMode="numeric" value={limit} onChange={(e) => setLimit(e.target.value.replace(/\D/g, ''))} />
          {err && <p role="alert" className="form-error">{err}</p>}
          <div className="acc-actions"><Button type="submit" aria-busy={create.isPending} disabled={create.isPending}>{t('Создать')}</Button><Button variant="secondary" onClick={() => { setOpen(false); setErr('') }}>{t('Отмена')}</Button></div>
        </form>
      )}
      {!open && err && <p role="alert" className="form-error">{err}</p>}
      {q.isPending && <Skeleton variant="table" />}
      {q.isError && <p role="alert" className="form-error">{messageOf(q.error)}</p>}
      {q.data && (q.data.length === 0 ? <Empty icon="tag">{t('Промокодов пока нет.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Код')}</th><th>{t('Скидка')}</th><th>{t('Мин. сумма')}</th><th>{t('Использован')}</th><th>{t('Действует до')}</th><th>{t('Статус')}</th><th></th></tr></thead>
            <tbody>
              {q.data.map((p) => (
                <tr key={p.id}>
                  <td><strong>{p.code}</strong></td>
                  <td>{p.type === 'FreeDelivery' ? t(promoTypeLabel(p.type)) : `${p.value} ${t(promoTypeLabel(p.type))}`}</td>
                  <td>{p.minOrderAmount}</td>
                  <td>{p.usedCount}{p.usageLimit ? ` / ${p.usageLimit}` : ''}</td>
                  <td>{p.validTo ? dateTime(p.validTo) : t('без срока')}</td>
                  <td>{p.isActive ? t('Активен') : t('Отключён')}</td>
                  <td>{p.isActive && <button type="button" className="adm-linkbtn" onClick={() => off.mutate(p.id)}>{t('Отключить')}</button>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      <BonusSettings />
    </>
  )
}
