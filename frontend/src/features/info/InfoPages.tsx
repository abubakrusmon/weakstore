import type { PointerEvent } from 'react'
import { Link, NavLink } from 'react-router-dom'
import { useStore } from '@/shared/config/useStore'
import { useI18n } from '@/shared/i18n/I18n'
import './info.css'

const icons = {
  box: 'M12 3 3 7.5v9L12 21l9-4.5v-9L12 3Zm-9 4.5 9 4.5 9-4.5M12 12v9',
  route: 'M6 19a2 2 0 1 0 0-4 2 2 0 0 0 0 4Zm12-10a2 2 0 1 0 0-4 2 2 0 0 0 0 4ZM8 17h7a3 3 0 0 0 0-6H9a3 3 0 0 1 0-6h7',
  check: 'M12 3 4 6v6c0 4.5 3.3 7.7 8 9 4.7-1.3 8-4.5 8-9V6l-8-3Zm-3.5 9 2.5 2.5 4.5-5',
  lock: 'M6 11h12a1 1 0 0 1 1 1v8a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1v-8a1 1 0 0 1 1-1Zm2 0V8a4 4 0 0 1 8 0v3',
  chat: 'M4 5h16v11H9l-5 4V5Zm4 4h8M8 12h5',
  truck: 'M3 6h11v10H3V6Zm11 4h4l3 3v3h-7M7 19a2 2 0 1 0 0-4 2 2 0 0 0 0 4Zm10 0a2 2 0 1 0 0-4 2 2 0 0 0 0 4Z',
  store: 'M4 10v10h16V10M3 10l2-6h14l2 6a3 3 0 0 1-6 0 3 3 0 0 1-6 0 3 3 0 0 1-6 0Zm7 10v-5h4v5',
  card: 'M3 6h18v12H3V6Zm0 4h18M7 15h4',
  gift: 'M4 11h16v10H4V11Zm-1-4h18v4H3V7Zm9 0v14M12 7S10 3 8 4s0 3 4 3Zm0 0s2-4 4-3 0 3-4 3Z',
  list: 'M9 6h11M9 12h11M9 18h11M4 6h.01M4 12h.01M4 18h.01',
  undo: 'M9 7 4 12l5 5M4 12h11a5 5 0 0 1 0 10',
  doc: 'M6 3h8l4 4v14H6V3Zm8 0v4h4M9 12h6M9 16h6',
}

type Block = { h: string; p: string[]; icon: keyof typeof icons; contacts?: boolean }

/** Пятно света в карточке идёт за курсором. */
function glow(e: PointerEvent<HTMLElement>) {
  const r = e.currentTarget.getBoundingClientRect()
  e.currentTarget.style.setProperty('--mx', `${e.clientX - r.left}px`)
  e.currentTarget.style.setProperty('--my', `${e.clientY - r.top}px`)
}

function Page({ title, lead, image, blocks }: { title: string; lead: string; image: string; blocks: Block[] }) {
  const { t } = useI18n()
  const shop = useStore()
  return (
    <section className="container info">
      <nav className="info-tabs" aria-label={t('Покупателям')}>
        <NavLink to="/about">{t('О нас')}</NavLink>
        <NavLink to="/delivery">{t('Доставка и оплата')}</NavLink>
        <NavLink to="/warranty">{t('Гарантия и возврат')}</NavLink>
      </nav>
      <header className="info-hero">
        <img src={image} alt="" />
        <h1>{t(title)}</h1>
        <p className="info-lead">{t(lead)}</p>
        <ul>
          <li>{t('Проверка при вручении')}</li>
          <li>{t('Оплата при получении')}</li>
          <li>{t('Бонусы за заказы')}</li>
        </ul>
      </header>
      <div className="info-grid">
        {blocks.map((b, i) => (
          <article key={b.h} className="info-card" onPointerMove={glow}>
            <span className="info-num" aria-hidden="true">{String(i + 1).padStart(2, '0')}</span>
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={icons[b.icon]} /></svg>
            <h2>{t(b.h)}</h2>
            {b.p.map((x) => <p key={x}>{t(x)}</p>)}
            {b.contacts && (
              <div className="info-contacts">
                <span>{t(shop.city)}{shop.address && `, ${shop.address}`}</span>
                {shop.phone && <a href={`tel:${shop.phone.replace(/[^+\d]/g, '')}`}>{shop.phone}</a>}
                {shop.email && <a href={`mailto:${shop.email}`}>{shop.email}</a>}
                {shop.workingHours && <span>{shop.workingHours}</span>}
              </div>
            )}
          </article>
        ))}
      </div>
      <div className="info-back">
        <Link to="/catalog" className="btn btn-primary">{t('Перейти в каталог')}</Link>
        <Link to="/">{t('← На главную')}</Link>
      </div>
    </section>
  )
}

export function AboutPage() {
  const { t } = useI18n()
  return (
    <Page image="/img/phones-trio.jpg" title={t('О нас')} lead={t('WeakStore — магазин смартфонов и аксессуаров с проверкой устройства при получении.')}
      blocks={[
        { h: t('Что мы продаём'), icon: 'box', p: [t('Смартфоны, умные часы, наушники, зарядные устройства и аксессуары: чехлы, защитные стёкла, кабели.'), t('Совместимые аксессуары показываем прямо на странице смартфона.')] },
        { h: t('Как мы работаем'), icon: 'route', p: [t('Заказ оформляется онлайн, а курьер привозит его в выбранный вами интервал времени.'), t('При вручении вы можете осмотреть и включить устройство — оплата после проверки.')] },
        { h: t('Честные данные'), icon: 'check', p: [t('IMEI и серийный номер указываются в заказе, а курьер сверяет их при передаче.'), t('Гарантийные документы хранятся в личном кабинете, их не нужно искать в почте.')] },
        { h: t('Безопасность аккаунта'), icon: 'lock', p: [t('Вход по паролю или SMS-коду, подтверждение e-mail и двухфакторная защита для тех, кто хочет больше безопасности.')] },
        { h: t('Связь с нами'), icon: 'chat', contacts: true, p: [t('Напишите или позвоните — поможем с выбором и заказом.')] },
      ]} />
  )
}

export function DeliveryPage() {
  const { t } = useI18n()
  return (
    <Page image="/img/delivery-poster.jpg" title={t('Доставка и оплата')} lead={t('Выберите курьера или самовывоз и удобный способ оплаты — всё это в оформлении заказа.')}
      blocks={[
        { h: t('Курьером'), icon: 'truck', p: [t('Укажите адрес, выберите день и интервал доставки. Доступные слоты показываются на этапе оформления.'), t('Стоимость доставки считается по зоне и сумме заказа; бесплатная доставка может быть по акции или промокоду.')] },
        { h: t('Самовывоз'), icon: 'store', p: [t('Заберите заказ в пункте выдачи в удобное время, без ожидания курьера.')] },
        { h: t('Оплата'), icon: 'card', p: [t('Онлайн картой, картой курьеру или наличными при получении.'), t('Сначала вы осматриваете устройство, потом платите.')] },
        { h: t('Скидки и бонусы'), icon: 'gift', p: [t('Промокод вводится в корзине. Бонусы начисляются за доставленные заказы, ими можно оплатить часть следующего.'), t('Один бонус равен одному сомони.')] },
        { h: t('Статусы заказа'), icon: 'list', p: [t('В личном кабинете виден весь путь заказа: подтверждён, собран, передан курьеру, доставлен.')] },
      ]} />
  )
}

export function WarrantyPage() {
  const { t } = useI18n()
  return (
    <Page image="/img/phone-pair.jpg" title={t('Гарантия и возврат')} lead={t('Срок гарантии указан в карточке каждого товара, а документы хранятся в вашем личном кабинете.')}
      blocks={[
        { h: t('Гарантия'), icon: 'doc', p: [t('Гарантийный срок зависит от товара и показан на его странице. Гарантия действует при соблюдении условий эксплуатации.')] },
        { h: t('Проверка при вручении'), icon: 'check', p: [t('Осмотрите устройство и убедитесь, что IMEI и серийный номер совпадают с заказом. Если что-то не так — откажитесь от получения.')] },
        { h: t('Возврат'), icon: 'undo', p: [t('Вернуть товар можно в сроки и по правилам, установленным законом о защите прав потребителей. Статус возврата виден в заказе.'), t('Бонусы и промокод, использованные в отменённом заказе, возвращаются на аккаунт.')] },
        { h: t('Что понадобится'), icon: 'box', p: [t('Номер заказа, сам товар в комплекте и, если есть, чек. Остальное мы найдём в вашем кабинете.')] },
      ]} />
  )
}
