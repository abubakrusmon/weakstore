import { useId, type ChangeEvent } from 'react'
import './ui.css'

type Props = { label: string; value: string; onChange: (digits: string) => void; error?: string; required?: boolean }

/** Номер Таджикистана: префикс +992 зафиксирован, пользователь вводит только 9 цифр. */
export function PhoneInput({ label, value, onChange, error, required }: Props) {
  const id = useId()
  const handle = (e: ChangeEvent<HTMLInputElement>) => {
    let d = e.target.value.replace(/\D/g, '')
    if (d.startsWith('992') && d.length > 9) d = d.slice(3) // вставили номер целиком
    onChange(d.slice(0, 9))
  }
  const view = value.replace(/^(\d{2})(\d{3})(\d{0,2})(\d{0,2})$/, (_m, a, b, c, d) => [a, b, c, d].filter(Boolean).join(' '))
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <div className="phone-wrap" data-invalid={!!error}>
        <span className="phone-prefix" aria-hidden="true">+992</span>
        <input id={id} type="tel" inputMode="numeric" autoComplete="tel-national" placeholder="90 000 00 00" value={view}
          onChange={handle} aria-invalid={!!error} aria-describedby={error ? `${id}-e` : undefined} required={required} />
      </div>
      {error && <span id={`${id}-e`} role="alert" className="field-error">{error}</span>}
    </div>
  )
}
