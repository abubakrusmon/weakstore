import { useI18n } from '@/shared/i18n/I18n'
import './ui.css'

type Variant = 'cards' | 'table' | 'list' | 'form'

const bar = (w: string, h = 14) => <span className="sk-bar" style={{ width: w, height: h }} />

const shapes: Record<Variant, { count: number; item: () => React.ReactNode }> = {
  cards: { count: 6, item: () => <>{bar('40px', 40)}{bar('60%', 12)}{bar('45%', 26)}</> },
  table: { count: 6, item: () => <>{bar('12%')}{bar('22%')}{bar('28%')}{bar('14%')}</> },
  list: { count: 3, item: () => <>{bar('35%', 18)}{bar('80%')}{bar('55%', 12)}</> },
  form: { count: 4, item: () => <>{bar('24%', 12)}{bar('100%', 44)}</> },
}

/** Заглушка на время загрузки. Для программ чтения с экрана остаётся прежняя подпись. */
export function Skeleton({ variant = 'table', label }: { variant?: Variant; label?: string }) {
  const { t } = useI18n()
  const { count, item } = shapes[variant]
  return (
    <div className={`sk sk-${variant}`} role="status" aria-busy="true">
      <span className="sr-only">{label ?? t('Загрузка…')}</span>
      {Array.from({ length: count }, (_, i) => <div key={i} className="sk-item" aria-hidden="true">{item()}</div>)}
    </div>
  )
}
