import { useId } from 'react'
import './ui.css'

type Props = { label: string; value: string; onChange: (v: string) => void; length?: number; autoFocus?: boolean }

/** Ввод кода: одна настоящая строка ввода (работает вставка и автозаполнение) и по клетке на каждую цифру. */
export function CodeInput({ label, value, onChange, length = 6, autoFocus }: Props) {
  const id = useId()
  const active = Math.min(value.length, length - 1)
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <div className="otp">
        <input id={id} className="otp-input" inputMode="numeric" autoComplete="one-time-code" maxLength={length} autoFocus={autoFocus}
          value={value} onChange={(e) => onChange(e.target.value.replace(/\D/g, '').slice(0, length))} />
        <div className="otp-boxes" aria-hidden="true">
          {Array.from({ length }, (_, i) => (
            <span key={i} className={'otp-box' + (value[i] ? ' filled' : '') + (i === active ? ' cur' : '')}>{value[i] ?? ''}</span>
          ))}
        </div>
      </div>
    </div>
  )
}
