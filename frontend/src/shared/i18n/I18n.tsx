import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { en, LANGS, tg, type Lang } from './dict'

const KEY = 'wk_lang'
const tables: Record<Lang, Record<string, string>> = { ru: {}, en, tg }

type Ctx = { lang: Lang; setLang: (l: Lang) => void; t: (ru: string) => string }
const I18nContext = createContext<Ctx>({ lang: 'ru', setLang: () => {}, t: (s) => s })

function initial(): Lang {
  try {
    const v = localStorage.getItem(KEY)
    if (v === 'ru' || v === 'en' || v === 'tg') return v
  } catch { /* хранилище недоступно */ }
  return 'ru'
}

export function I18nProvider({ children }: { children: ReactNode }) {
  const [lang, setLangState] = useState<Lang>(initial)
  useEffect(() => { document.documentElement.lang = lang === 'tg' ? 'tg' : lang }, [lang])
  const setLang = useCallback((l: Lang) => {
    setLangState(l)
    try { localStorage.setItem(KEY, l) } catch { /* ignore */ }
  }, [])
  const t = useCallback((ru: string) => tables[lang][ru] ?? ru, [lang])
  const value = useMemo(() => ({ lang, setLang, t }), [lang, setLang, t])
  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>
}

export const useI18n = () => useContext(I18nContext)
export { LANGS }
export type { Lang }
