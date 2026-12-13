import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { opsApi, type BonusSettingsData } from './opsApi'
import { Check } from './ui'

function Form({ initial }: { initial: BonusSettingsData }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [on, setOn] = useState(initial.isEnabled)
  const [accrual, setAccrual] = useState(String(initial.accrualPercent))
  const [spend, setSpend] = useState(String(initial.maxSpendPercent))
  const [days, setDays] = useState(String(initial.lifetimeDays))
  const num = (v: string) => Number(v.replace(',', '.'))
  const save = useMutation({
    mutationFn: () => opsApi.saveBonusSettings({ isEnabled: on, accrualPercent: num(accrual), maxSpendPercent: num(spend), lifetimeDays: num(days) }),
    onSuccess: (s) => qc.setQueryData(['adm-bonus-settings'], s),
  })
  const submit = (e: FormEvent) => { e.preventDefault(); save.mutate() }
  return (
    <form className="adm-panel" onSubmit={submit} aria-label={t('Бонусная программа')}>
      <h2>{t('Бонусная программа')}</h2>
      <Check label={t('Включена')} checked={on} onChange={setOn} />
      <Input label={t('Начислять, % от заказа')} inputMode="decimal" value={accrual} onChange={(e) => setAccrual(e.target.value)} />
      <Input label={t('Оплачивать бонусами не более, %')} inputMode="decimal" value={spend} onChange={(e) => setSpend(e.target.value)} />
      <Input label={t('Срок жизни баллов, дней')} inputMode="numeric" value={days} onChange={(e) => setDays(e.target.value)} />
      {save.isError && <p role="alert" className="form-error">{messageOf(save.error)}</p>}
      {save.isSuccess && <p role="status">{t('Сохранено.')}</p>}
      <span className="adm-inline"><Button type="submit" disabled={save.isPending}>{t('Сохранить')}</Button></span>
    </form>
  )
}

export function BonusSettings() {
  const { can } = useAuth()
  const q = useQuery({ queryKey: ['adm-bonus-settings'], queryFn: opsApi.bonusSettings, enabled: can('bonuses.manage'), retry: false })
  return q.data && typeof q.data.accrualPercent === 'number' ? <Form initial={q.data} /> : null
}
