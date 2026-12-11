import { useEffect, useRef, useState } from 'react'
import { useI18n, LANGS } from '@/shared/i18n/I18n'
import { Icon } from '@/features/admin/icons'

const NAMES: Record<string, string> = { ru: 'Русский', en: 'English', tg: 'Тоҷикӣ' }

export function LangMenu() {
  const { t, lang, setLang } = useI18n()
  const [open, setOpen] = useState(false)
  const box = useRef<HTMLDivElement>(null)
  const current = LANGS.find((l) => l.code === lang) ?? LANGS[0]

  useEffect(() => {
    if (!open) return
    const down = (e: MouseEvent) => { if (box.current && !box.current.contains(e.target as Node)) setOpen(false) }
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false) }
    document.addEventListener('mousedown', down)
    document.addEventListener('keydown', key)
    return () => { document.removeEventListener('mousedown', down); document.removeEventListener('keydown', key) }
  }, [open])

  return (
    <div className="lang" ref={box}>
      <button type="button" className="lang-btn" aria-label={t('Язык')} aria-haspopup="listbox" aria-expanded={open} onClick={() => setOpen(!open)}>
        <span className="lang-code">{current.label}</span>
        <span className={open ? 'lang-caret up' : 'lang-caret'} aria-hidden="true">▾</span>
      </button>
      {open && (
        <ul className="lang-list" role="listbox" aria-label={t('Язык')}>
          {LANGS.map((l) => (
            <li key={l.code} role="option" aria-selected={l.code === lang} tabIndex={0}
              className={l.code === lang ? 'lang-opt on' : 'lang-opt'}
              onClick={() => { setLang(l.code); setOpen(false) }}
              onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); setLang(l.code); setOpen(false) } }}>
              <span className="lang-badge">{l.label}</span>
              <span className="lang-name">{NAMES[l.code]}</span>
              <span className="lang-tick" aria-hidden="true">{l.code === lang ? <Icon name="check" size={16} /> : null}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
