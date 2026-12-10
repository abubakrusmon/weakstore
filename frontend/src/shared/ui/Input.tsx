import type { InputHTMLAttributes } from 'react'
import { useId } from 'react'
import './ui.css'

type Props = InputHTMLAttributes<HTMLInputElement> & { label: string; error?: string }

export function Input({ label, error, id, ...rest }: Props) {
  const auto = useId()
  const fid = id ?? auto
  return (
    <div className="field">
      <label htmlFor={fid}>{label}</label>
      <input id={fid} aria-invalid={!!error} aria-describedby={error ? `${fid}-e` : undefined} {...rest} />
      {error && <span id={`${fid}-e`} role="alert" className="field-error">{error}</span>}
    </div>
  )
}
