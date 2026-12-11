import { useId, type ReactNode, type TextareaHTMLAttributes } from 'react'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Select } from '@/shared/ui/Select'
import { useI18n } from '@/shared/i18n/I18n'
import { Skeleton } from '@/shared/ui/Skeleton'
import { usePresence } from '@/shared/lib/motion'

/** Мелкие общие части экранов панели. */

export function QueryState({ q }: { q: { isPending: boolean; isError: boolean; error: unknown } }) {
  if (q.isError) return <p role="alert" className="form-error">{messageOf(q.error)}</p>
  if (q.isPending) return <Skeleton variant="table" />
  return null
}

export function FormError({ text }: { text: string }) {
  return text ? <p role="alert" className="form-error">{text}</p> : null
}

export function Notice({ text, onClose }: { text: ReactNode; onClose: () => void }) {
  const { t } = useI18n()
  const { shown, leaving } = usePresence(text)
  if (!shown) return null
  return <div className={'adm-notice' + (leaving ? ' leaving' : '')} role="status">{shown}<button type="button" onClick={onClose}>{t('Закрыть')}</button></div>
}

export function Textarea({ label, ...rest }: TextareaHTMLAttributes<HTMLTextAreaElement> & { label: string }) {
  const id = useId()
  return <div className="field adm-textfield"><label htmlFor={id}>{label}</label><textarea id={id} rows={4} {...rest} /></div>
}

export function Check({ label, checked, onChange, disabled }: { label: ReactNode; checked: boolean; onChange: (v: boolean) => void; disabled?: boolean }) {
  return <label className="co-choice"><input type="checkbox" checked={checked} disabled={disabled} onChange={(e) => onChange(e.target.checked)} /><span>{label}</span></label>
}

export function Choice({ label, value, onChange, children }: { label: string; value: string; onChange: (v: string) => void; children: ReactNode }) {
  const id = useId()
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <Select id={id} className="co-select" value={value} onChange={(e) => onChange(e.target.value)}>{children}</Select>
    </div>
  )
}

/** Несколько значений из списка: галочки в рамке с прокруткой. */
export function MultiPick({ legend, options, value, onChange, empty }: {
  legend: string; options: { id: string; label: string }[]; value: string[]; onChange: (v: string[]) => void; empty?: string
}) {
  const { t } = useI18n()
  return (
    <fieldset className="adm-roles adm-pick">
      <legend>{legend}{value.length > 0 && ` (${value.length})`}</legend>
      {options.length === 0 && <p className="adm-muted">{empty ?? t('Выбирать не из чего.')}</p>}
      {options.map((o) => (
        <Check key={o.id} label={o.label} checked={value.includes(o.id)}
          onChange={(on) => onChange(on ? [...value, o.id] : value.filter((x) => x !== o.id))} />
      ))}
    </fieldset>
  )
}

export function FormActions({ busy, submit, onCancel }: { busy: boolean; submit?: string; onCancel: () => void }) {
  const { t } = useI18n()
  return (
    <div className="acc-actions">
      <Button type="submit" aria-busy={busy} disabled={busy}>{submit ?? t('Сохранить')}</Button>
      <Button variant="secondary" onClick={onCancel}>{t('Отмена')}</Button>
    </div>
  )
}

export function Pager({ page, total, pageSize, onPage }: { page: number; total: number; pageSize: number; onPage: (p: number) => void }) {
  const { t } = useI18n()
  const pages = Math.max(1, Math.ceil(total / pageSize))
  if (pages <= 1) return null
  return (
    <div className="acc-pager">
      <Button variant="secondary" disabled={page <= 1} onClick={() => onPage(page - 1)}>{t('Назад')}</Button>
      <span>{page} / {pages}</span>
      <Button variant="secondary" disabled={page >= pages} onClick={() => onPage(page + 1)}>{t('Далее')}</Button>
    </div>
  )
}

/** Значение для <input type="datetime-local"> из ISO и обратно (местное время браузера). */
export const toLocalInput = (iso: string | null | undefined) => {
  if (!iso) return ''
  const d = new Date(iso)
  return new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
}
export const fromLocalInput = (v: string) => (v ? new Date(v).toISOString() : null)
