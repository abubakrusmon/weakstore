import type { PointerEvent } from 'react'
import { Link } from 'react-router-dom'
import { Icon } from '@/features/admin/icons'
import { useI18n } from '@/shared/i18n/I18n'
import './cta.css'

const chips = [
  { icon: 'truck', t: 'Бесплатная доставка' },
  { icon: 'shield', t: 'Проверка при вручении' },
  { icon: 'gift', t: 'Бонусы за заказы' },
]

/** Свет и картинка тянутся за курсором. */
function follow(e: PointerEvent<HTMLDivElement>) {
  const box = e.currentTarget.getBoundingClientRect()
  const x = (e.clientX - box.left) / box.width
  const y = (e.clientY - box.top) / box.height
  e.currentTarget.style.setProperty('--x', `${(x * 100).toFixed(1)}%`)
  e.currentTarget.style.setProperty('--y', `${(y * 100).toFixed(1)}%`)
  e.currentTarget.style.setProperty('--px', (x - 0.5).toFixed(3))
  e.currentTarget.style.setProperty('--py', (y - 0.5).toFixed(3))
}

function rest(e: PointerEvent<HTMLDivElement>) {
  e.currentTarget.style.setProperty('--px', '0')
  e.currentTarget.style.setProperty('--py', '0')
}

export function Cta() {
  const { t } = useI18n()
  return (
    <section className="container sect" aria-label={t('Присоединяйтесь')}>
      <div className="cta" data-rv onPointerMove={follow} onPointerLeave={rest}>
        <span className="cta-bg" aria-hidden="true" />
        <span className="cta-glow" aria-hidden="true" />
        <span className="cta-sweep" aria-hidden="true" />
        <span className="cta-light" aria-hidden="true" />
        <span className="cta-ring" aria-hidden="true" />
        <div className="cta-copy">
          <h2>{t('Готовы выбрать свой смартфон?')}</h2>
          <p>{t('Зарегистрируйтесь — и каталог откроется сразу.')}</p>
          <div className="hero-actions">
            <Link to="/register" className="btn btn-white cta-go">{t('Зарегистрироваться')}<span aria-hidden="true">→</span></Link>
            <Link to="/login" className="btn btn-secondary">{t('У меня уже есть аккаунт')}</Link>
          </div>
        </div>
        <ul className="cta-chips">
          {chips.map((c) => <li key={c.t}><span aria-hidden="true"><Icon name={c.icon} size={20} /></span>{t(c.t)}</li>)}
        </ul>
      </div>
    </section>
  )
}
