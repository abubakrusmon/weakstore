import type { PointerEvent } from 'react'
import { Link } from 'react-router-dom'
import { useI18n } from '@/shared/i18n/I18n'
import { useStore } from '@/shared/config/useStore'
import './delivery.css'

/** Курсор двигает кадр и пятно света: координаты кладём в CSS-переменные, без перерисовки React. */
function follow(e: PointerEvent<HTMLDivElement>) {
  const r = e.currentTarget.getBoundingClientRect()
  e.currentTarget.style.setProperty('--px', ((e.clientX - r.left) / r.width).toFixed(3))
  e.currentTarget.style.setProperty('--py', ((e.clientY - r.top) / r.height).toFixed(3))
}

export function FreeDelivery() {
  const { t } = useI18n()
  const { city, name } = useStore()
  const steps = [t('Вы оформляете заказ'), t('Курьер выезжает к вам'), t('Проверка при вручении'), t('Оплата онлайн или курьеру')]
  return (
    <section className="container sect" aria-label={t('Бесплатная доставка')}>
      <div className="fd" data-rv onPointerMove={follow}>
        {/* фургон едет по дороге от магазина к дому; ролик склеен в бесконечную петлю */}
        <div className="fd-media">
          <video className="fd-video" autoPlay muted loop playsInline preload="metadata" poster="/img/delivery-poster.jpg" aria-label={`${name} → ${t('Ваш дом')}`} tabIndex={-1}>
            <source src="/img/delivery.mp4" type="video/mp4" />
          </video>
        </div>
        <div className="fd-speed" aria-hidden="true"><i /><i /><i /><i /><i /></div>
        <div className="fd-text">
          <span className="fd-sub"><i aria-hidden="true" />{t('Курьером по городу {city}', { city: t(city) })}</span>
          <strong>{t('Бесплатная доставка')}</strong>
          <Link to="/catalog" className="fd-go">{t('Перейти в каталог')} <span aria-hidden="true">→</span></Link>
        </div>
        <div className="fd-cloud"><b>0</b><small>{t('сомони')}</small></div>
        <ol className="fd-steps">
          {steps.map((s, i) => <li key={s}><b aria-hidden="true">{i + 1}</b>{s}</li>)}
        </ol>
      </div>
    </section>
  )
}
