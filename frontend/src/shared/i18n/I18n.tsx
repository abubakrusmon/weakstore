import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { en, LANGS, tg, type Lang } from './dict'
import { enPanels, tgPanels } from './dict.panels'
import { enUi, tgUi } from './dict.ui'
import { enMore, tgMore } from './dict.more'

const KEY = 'wk_lang'
const tables: Record<Lang, Record<string, string>> = { ru: {}, en: { ...en, ...enPanels, ...enUi, ...enMore }, tg: { ...tg, ...tgPanels, ...tgUi, ...tgMore } }

export type Translate = (ru: string, vars?: Record<string, string | number>) => string

/** Подстановки вида {name} заполняются после перевода. */
export const fill: Translate = (text, vars) =>
  vars ? text.replace(/\{(\w+)\}/g, (m, k) => (k in vars ? String(vars[k]) : m)) : text

type Ctx = { lang: Lang; setLang: (l: Lang) => void; t: Translate }
const I18nContext = createContext<Ctx>({ lang: 'ru', setLang: () => {}, t: fill })

function initial(): Lang {
  try {
    const v = localStorage.getItem(KEY)
    if (v === 'ru' || v === 'en' || v === 'tg') return v
  } catch { /* хранилище недоступно */ }
  return 'ru'
}

let active: Lang = initial()

/** Перевод вне компонентов (ошибки, подписи в хелперах): берёт язык, выбранный сейчас. */
export const translate: Translate = (ru, vars) => fill(tables[active][ru] ?? ru, vars)

export function I18nProvider({ children }: { children: ReactNode }) {
  const [lang, setLangState] = useState<Lang>(initial)
  active = lang
  useEffect(() => { document.documentElement.lang = lang === 'tg' ? 'tg' : lang }, [lang])
  const setLang = useCallback((l: Lang) => {
    setLangState(l)
    try { localStorage.setItem(KEY, l) } catch { /* ignore */ }
  }, [])
  const t = useCallback<Translate>((ru, vars) => fill(tables[lang][ru] ?? ru, vars), [lang])
  const value = useMemo(() => ({ lang, setLang, t }), [lang, setLang, t])
  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>
}

export const useI18n = () => useContext(I18nContext)
export { LANGS }
export type { Lang }
