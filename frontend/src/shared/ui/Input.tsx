import type { InputHTMLAttributes } from 'react'
import { useId, useState } from 'react'
import './ui.css'
import { useI18n } from '@/shared/i18n/I18n'

type Props = InputHTMLAttributes<HTMLInputElement> & { label: string; error?: string }

export function Input({ label, error, id, type, ...rest }: Props) {
  const auto = useId()
  const fid = id ?? auto
  const [shown, setShown] = useState(false)
  const secret = type === 'password'
  const { t } = useI18n()
  const field = (
    <input id={fid} type={secret && shown ? 'text' : type} aria-invalid={!!error} aria-describedby={error ? `${fid}-e` : undefined} {...rest} />
  )
  return (
    <div className="field">
      <label htmlFor={fid}>{label}</label>
      {secret ? (
        <div className="pw-wrap">
          {field}
          <button type="button" className="pw-eye" aria-label={shown ? t('Скрыть') : t('Показать')} aria-pressed={shown} onClick={() => setShown(!shown)}>
            <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
              <path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z" />
              <circle cx="12" cy="12" r="3" />
              {shown && <path d="M3 3l18 18" />}
            </svg>
          </button>
        </div>
      ) : field}
      {error && <span id={`${fid}-e`} role="alert" className="field-error">{error}</span>}
    </div>
  )
}
