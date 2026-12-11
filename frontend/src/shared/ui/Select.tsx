import { Children, Fragment, isValidElement, useEffect, useId, useRef, useState, type ReactElement, type ReactNode } from 'react'
import './select.css'
import { usePresence } from '@/shared/lib/motion'

interface Opt { value: string; label: ReactNode }

/** Достаём <option> из детей, включая вложенные фрагменты и массивы. */
function collect(children: ReactNode, out: Opt[] = []): Opt[] {
  Children.forEach(children, (c) => {
    if (!isValidElement(c)) return
    const el = c as ReactElement<{ value?: string | number; children?: ReactNode }>
    if (el.type === Fragment) collect(el.props.children, out)
    else if (el.type === 'option') out.push({ value: String(el.props.value ?? ''), label: el.props.children })
  })
  return out
}

interface Props {
  value: string
  onChange: (e: { target: { value: string } }) => void
  children: ReactNode
  id?: string
  className?: string
  disabled?: boolean
  'aria-label'?: string
}

/** Замена нативному <select>: свой выпадающий список в стиле сайта (светлая и тёмная тема). Те же props, что у select. */
export function Select({ value, onChange, children, id, className = '', disabled, 'aria-label': ariaLabel }: Props) {
  const opts = collect(children)
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(0)
  const root = useRef<HTMLDivElement>(null)
  const listId = useId()
  const { shown, leaving } = usePresence(open, 140)
  const cur = opts.find((o) => o.value === value) ?? opts[0]

  useEffect(() => {
    if (!open) return
    const off = (e: PointerEvent) => { if (!root.current?.contains(e.target as Node)) setOpen(false) }
    document.addEventListener('pointerdown', off)
    return () => document.removeEventListener('pointerdown', off)
  }, [open])

  const openList = () => { setActive(Math.max(0, opts.findIndex((o) => o.value === value))); setOpen(true) }
  const pick = (i: number) => { const o = opts[i]; if (o) onChange({ target: { value: o.value } }); setOpen(false) }

  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === 'Escape') { setOpen(false); return }
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault()
      if (!open) { openList(); return }
      setActive((a) => Math.min(opts.length - 1, Math.max(0, a + (e.key === 'ArrowDown' ? 1 : -1))))
    } else if (e.key === 'Enter' || e.key === ' ') {
      e.preventDefault()
      if (open) pick(active); else openList()
    } else if (e.key === 'Tab') setOpen(false)
  }

  return (
    <div className="sel" ref={root}>
      <button
        type="button" id={id} className={`sel-btn ${className}`} disabled={disabled} aria-label={ariaLabel}
        aria-haspopup="listbox" aria-expanded={open} aria-controls={open ? listId : undefined}
        onClick={() => (open ? setOpen(false) : openList())} onKeyDown={onKey}
      >
        <span className="sel-val">{cur?.label}</span>
        <svg className="sel-chev" width="14" height="14" viewBox="0 0 14 14" aria-hidden="true"><path d="M3 5l4 4 4-4" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" /></svg>
      </button>
      {shown && (
        <ul className={'sel-list' + (leaving ? ' leaving' : '')} role="listbox" id={listId} aria-hidden={leaving || undefined}>
          {opts.map((o, i) => (
            <li
              key={o.value + i} role="option" aria-selected={o.value === value}
              className={`sel-opt${o.value === value ? ' on' : ''}${i === active ? ' act' : ''}`}
              onPointerEnter={() => setActive(i)} onClick={() => pick(i)}
            >
              <span>{o.label}</span>
              {o.value === value && <svg width="14" height="14" viewBox="0 0 14 14" aria-hidden="true"><path d="M2.5 7.5l3 3 6-6.5" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" /></svg>}
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
