import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { courierAdminApi, type Tariffs as Rates } from './courierAdminApi'
import { FormError, QueryState } from './ui'

function Form({ rates }: { rates: Rates }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [order, setOrder] = useState(String(rates.ratePerOrder))
  const [failed, setFailed] = useState(String(rates.ratePerFailed))
  const [err, setErr] = useState('')
  const save = useMutation({
    mutationFn: (b: Rates) => courierAdminApi.setTariffs(b),
    onSuccess: (r) => { qc.setQueryData(['adm-tariffs'], r); setErr('') },
    onError: (e) => setErr(messageOf(e)),
  })
  const submit = (e: FormEvent) => {
    e.preventDefault()
    const a = Number(order.replace(',', '.')), b = Number(failed.replace(',', '.'))
    if (!order.trim() || !failed.trim() || !(a >= 0 && a <= 10000) || !(b >= 0 && b <= 10000)) return setErr(t('Ставка — от 0 до 10000 сомони.'))
    save.mutate({ ratePerOrder: a, ratePerFailed: b })
  }
  return (
    <form className="adm-inline adm-tariffs" onSubmit={submit} noValidate>
      <Input label={t('За доставленный заказ, сом.')} inputMode="decimal" value={order} onChange={(e) => setOrder(e.target.value)} />
      <Input label={t('За недоставку, сом.')} inputMode="decimal" value={failed} onChange={(e) => setFailed(e.target.value)} />
      <Button type="submit" variant="secondary" aria-busy={save.isPending} disabled={save.isPending}>{t('Сохранить тарифы')}</Button>
      {save.isSuccess && !err && <span role="status" className="adm-muted">{t('Сохранено.')}</span>}
      <FormError text={err} />
    </form>
  )
}

export function Tariffs() {
  const { t } = useI18n()
  const q = useQuery({ queryKey: ['adm-tariffs'], queryFn: courierAdminApi.tariffs, retry: false })
  return (
    <section className="adm-panel" aria-label={t('Тарифы')}>
      <h2>{t('Тарифы')}</h2>
      {q.data ? <Form rates={q.data} /> : <QueryState q={q} />}
    </section>
  )
}
