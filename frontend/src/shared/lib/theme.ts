import { useCallback, useState } from 'react'

export type Theme = 'light' | 'dark'
const KEY = 'wk_theme'

function initial(): Theme {
  try {
    const saved = localStorage.getItem(KEY)
    if (saved === 'dark' || saved === 'light') return saved
    if (typeof window.matchMedia === 'function' && window.matchMedia('(prefers-color-scheme: dark)').matches) return 'dark'
  } catch { /* хранилище недоступно */ }
  return 'light'
}

export function applyTheme(t: Theme) {
  if (t === 'dark') document.documentElement.setAttribute('data-theme', 'dark')
  else document.documentElement.removeAttribute('data-theme')
}

export function useTheme() {
  const [theme, setTheme] = useState<Theme>(initial)
  const toggle = useCallback(() => {
    const next: Theme = theme === 'dark' ? 'light' : 'dark'
    const root = document.documentElement
    root.classList.add('theme-fade')
    window.setTimeout(() => root.classList.remove('theme-fade'), 1000)
    setTheme(next)
    applyTheme(next)
    try { localStorage.setItem(KEY, next) } catch { /* ignore */ }
  }, [theme])
  return { theme, toggle }
}
