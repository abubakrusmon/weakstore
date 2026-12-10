import type { ButtonHTMLAttributes } from 'react'
import './ui.css'

type Variant = 'primary' | 'secondary' | 'white'
type Props = ButtonHTMLAttributes<HTMLButtonElement> & { variant?: Variant; full?: boolean }

export function Button({ variant = 'primary', full, className = '', type = 'button', ...rest }: Props) {
  return <button type={type} className={`btn btn-${variant}${full ? ' btn-full' : ''} ${className}`} {...rest} />
}
