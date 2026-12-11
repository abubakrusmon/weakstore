import { useI18n } from '@/shared/i18n/I18n'
export function Placeholder({ title }: { title: string }) {
  const { t } = useI18n()
  return (
    <section className="container" style={{ paddingTop: 64 }}>
      <h1 style={{ fontSize: 48, margin: 0 }}>{t(title)}</h1>
      <p style={{ color: 'var(--text-3)' }}>{t('Раздел будет реализован в следующих частях плана.')}</p>
    </section>
  )
}
