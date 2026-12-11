import type { Ad } from './ads'
import { useI18n } from '@/shared/i18n/I18n'

export function AdBanner({ ad }: { ad: Ad }) {
  const { t } = useI18n()
  if (ad.img) {
    const pic = (
      <>
        <img className="ad-pic" src={ad.img} alt={`${ad.brand}: ${t(ad.title)}`} loading="lazy" />
        <span className="ad-mark">{t('Реклама · пример')}</span>
      </>
    )
    return ad.href
      ? <a className="ad ad-img" style={{ background: ad.color }} href={ad.href} target="_blank" rel="sponsored noopener noreferrer">{pic}</a>
      : <aside className="ad ad-img" style={{ background: ad.color }} aria-label={t('Реклама')}>{pic}</aside>
  }
  const body = (
    <>
      <span className="ad-brand">{ad.brand}</span>
      <span className="ad-copy"><strong>{t(ad.title)}</strong><span>{t(ad.text)}</span></span>
      <span className="ad-mark">{t('Реклама · пример')}</span>
    </>
  )
  return ad.href
    ? <a className="ad" style={{ background: ad.color }} href={ad.href} target="_blank" rel="sponsored noopener noreferrer">{body}</a>
    : <aside className="ad" style={{ background: ad.color }} aria-label={t('Реклама')}>{body}</aside>
}
