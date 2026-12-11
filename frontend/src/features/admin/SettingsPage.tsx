import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { superApi, type Setting } from './superApi'
import { Check, Choice, FormError, QueryState } from './ui'

const MAINTENANCE = 'system.maintenance'
const SWITCHES = [MAINTENANCE, 'delivery.auto_assign_enabled']
const PHOTO_MODE = 'delivery.photo_required_mode'

function Form({ settings }: { settings: Setting[] }) {
  const { t } = useI18n()
  const qc = useQueryClient()
  const [changed, setChanged] = useState<Record<string, string>>({})
  const [err, setErr] = useState('')
  const save = useMutation({
    mutationFn: superApi.saveSettings,
    onSuccess: (r) => { qc.setQueryData(['adm-settings'], r); setChanged({}); setErr('') },
    onError: (e) => setErr(messageOf(e)),
  })
  const value = (s: Setting) => changed[s.key] ?? s.value
  const set = (s: Setting, v: string) => {
    save.reset()
    const next = { ...changed, [s.key]: v }
    if (v === s.value) delete next[s.key]
    setChanged(next)
  }
  const submit = (e: FormEvent) => {
    e.preventDefault()
    // Сервер принимает числа с точкой, а вводят их и с запятой.
    const values = Object.fromEntries(Object.entries(changed).map(([k, v]) => [k, settings.find((s) => s.key === k)?.type === 'number' ? v.trim().replace(',', '.') : v]))
    if (values[MAINTENANCE] === '1' && !window.confirm(t('Закрыть магазин для покупателей?'))) return
    save.mutate(values)
  }
  return (
    <form className="adm-form" onSubmit={submit} noValidate aria-label={t('Настройки магазина')}>
      {settings.map((s) => s.key === PHOTO_MODE
        ? (
          <Choice key={s.key} label={t('Когда обязательно фото вручения')} value={value(s)} onChange={(v) => set(s, v)}>
            <option value="never">{t('Никогда')}</option>
            <option value="failed_only">{t('Только при недоставке')}</option>
            <option value="always">{t('Всегда')}</option>
          </Choice>
        )
        : SWITCHES.includes(s.key)
        ? <Check key={s.key} label={s.title} checked={Number(value(s)) === 1} onChange={(on) => set(s, on ? '1' : '0')} />
        : <Input key={s.key} label={s.title} inputMode={s.type === 'number' ? 'decimal' : undefined} maxLength={200} value={value(s)} onChange={(e) => set(s, e.target.value)} />)}
      <FormError text={err} />
      {save.isSuccess && <p role="status" className="adm-muted">{t('Сохранено.')}</p>}
      <div><Button type="submit" aria-busy={save.isPending} disabled={save.isPending || Object.keys(changed).length === 0}>{t('Сохранить')}</Button></div>
    </form>
  )
}

export function SettingsPage() {
  const { t } = useI18n()
  const q = useQuery({ queryKey: ['adm-settings'], queryFn: superApi.settings, retry: false })
  return (
    <>
      <h1>{t('Настройки магазина')}</h1>
      {q.data ? <Form settings={q.data} /> : <QueryState q={q} />}
    </>
  )
}
