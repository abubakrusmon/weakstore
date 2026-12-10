import type { Ad } from './ads'

export function AdBanner({ ad }: { ad: Ad }) {
  if (ad.img) {
    const pic = (
      <>
        <img className="ad-pic" src={ad.img} alt={`${ad.brand}: ${ad.title}`} loading="lazy" />
        <span className="ad-mark">Реклама · пример</span>
      </>
    )
    return ad.href
      ? <a className="ad ad-img" style={{ background: ad.color }} href={ad.href} target="_blank" rel="sponsored noopener noreferrer">{pic}</a>
      : <aside className="ad ad-img" style={{ background: ad.color }} aria-label="Реклама">{pic}</aside>
  }
  const body = (
    <>
      <span className="ad-brand">{ad.brand}</span>
      <span className="ad-copy"><strong>{ad.title}</strong><span>{ad.text}</span></span>
      <span className="ad-mark">Реклама · пример</span>
    </>
  )
  return ad.href
    ? <a className="ad" style={{ background: ad.color }} href={ad.href} target="_blank" rel="sponsored noopener noreferrer">{body}</a>
    : <aside className="ad" style={{ background: ad.color }} aria-label="Реклама">{body}</aside>
}
