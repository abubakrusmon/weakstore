import { useState } from 'react'

import { stockImage } from '@/shared/lib/stockImage'
import { useI18n } from '@/shared/i18n/I18n'

export function Gallery({ images, name }: { images: string[]; name: string }) {
  const { t } = useI18n()
  const [i, setI] = useState(0)
  const cur = images[Math.min(i, images.length - 1)]
  return (
    <div className="gal">
      <div className="gal-main">
        {cur ? <img src={cur} alt={name} /> : <img className="gal-stock" src={stockImage(name)} alt="" />}
      </div>
      {images.length > 1 && (
        <div className="gal-thumbs" role="tablist" aria-label={t('Фотографии товара')}>
          {images.map((src, n) => (
            <button key={src + n} type="button" role="tab" aria-selected={n === i} aria-label={t('Фото {n}', { n: n + 1 })}
              className={n === i ? 'on' : ''} onClick={() => setI(n)}>
              <img src={src} alt="" loading="lazy" />
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
