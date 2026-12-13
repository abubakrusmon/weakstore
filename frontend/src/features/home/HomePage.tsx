import { useEffect, type PointerEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { catalogApi } from '@/features/catalog/catalogApi'
import { stockImage } from '@/shared/lib/stockImage'
import { useI18n } from '@/shared/i18n/I18n'
import { useAuth } from '@/features/auth/AuthContext'
import { VideoShowcase } from './VideoShowcase'
import { Showcase } from '@/features/shopper/Showcase'
import { Icon } from '@/features/admin/icons'
import { Skeleton } from '@/shared/ui/Skeleton'
import './home.css'

const advantages = [
  { icon: 'check', t: 'Оригинальная продукция', d: 'IMEI и серийный номер указаны в заказе, курьер сверяет их при вручении.' },
  { icon: 'shield', t: 'Гарантия', d: 'Срок указан в карточке товара, документ хранится в личном кабинете.' },
  { icon: 'phone', t: 'Проверка при вручении', d: 'Осмотрите и включите устройство при курьере — до оплаты.' },
  { icon: 'truck', t: 'Быстрая доставка', d: 'Выберите удобное время доставки или заберите заказ сами.' },
]


const iphoneModels = (() => {
  const out = ['iPhone X', 'iPhone XR', 'iPhone XS', 'iPhone XS Max']
  for (const n of [11, 12, 13, 14, 15, 16, 17]) out.push(`iPhone ${n}`, `iPhone ${n} Pro`, `iPhone ${n} Pro Max`)
  out.push('iPhone 18', 'iPhone 18 Pro', 'iPhone 18 Pro Max')
  return out
})()

function Marquee({ reverse = false }: { reverse?: boolean }) {
  const list = reverse ? [...iphoneModels].reverse() : iphoneModels
  return (
    <div className={`marquee${reverse ? ' marquee-rev' : ''}`} aria-hidden="true">
      <div className="marquee-track">
        {[0, 1].map((k) => <div key={k} className="marquee-set">{list.map((m) => <span key={m + k}>{m}</span>)}</div>)}
      </div>
    </div>
  )
}

const perks = [
  { icon: 'gift', t: 'Бонусы за заказы', d: 'За каждый доставленный заказ начисляются бонусы. Один бонус — один рубль, ими можно оплатить часть следующей покупки.' },
  { icon: 'tag', t: 'Промокоды и акции', d: 'Скидки на аксессуары, бесплатная доставка и приветственный промокод для новых покупателей.' },
  { icon: 'heart', t: 'Избранное и цены', d: 'Добавляйте товары в избранное — если цена упадёт, вы увидите отметку на карточке.' },
  { icon: 'plug', t: 'Совместимые аксессуары', d: 'На странице смартфона показываем чехлы и стёкла, которые подходят именно к нему.' },
  { icon: 'compare', t: 'Сравнение моделей', d: 'Сравнивайте характеристики смартфонов рядом: память, экран, NFC и другое.' },
  { icon: 'users', t: 'Личный кабинет', d: 'История заказов, адреса, гарантийные документы и защита входа по SMS и двухфакторной проверке.' },
]

const faq = [
  { q: 'Почему каталог виден только после регистрации?', a: 'Мы показываем цены и наличие зарегистрированным покупателям. Регистрация занимает минуту: телефон или e-mail и код подтверждения.' },
  { q: 'Можно ли проверить телефон до оплаты?', a: 'Да. Курьер привозит устройство, вы осматриваете его, включаете и сверяете IMEI с заказом, и только потом платите.' },
  { q: 'Какие способы оплаты доступны?', a: 'Картой онлайн, картой курьеру или наличными при получении. Бонусы и промокод применяются в корзине.' },
  { q: 'Как работает гарантия?', a: 'Срок гарантии указан в карточке товара. Документ хранится в личном кабинете, и его всегда можно найти.' },
  { q: 'Что если заказ придётся отменить?', a: 'Отмените его в личном кабинете: использованные бонусы и промокод вернутся на ваш аккаунт.' },
  { q: 'Как быстро привезут?', a: 'Вы сами выбираете день и интервал времени при оформлении. Можно также забрать заказ самовывозом.' },
]

const offer = [
  { t: 'Смартфоны', d: 'Флагманы и модели на каждый день, с гарантией.', img: '/img/phones-trio.jpg' },
  { t: 'Умные часы', d: 'Часы и фитнес-браслеты для спорта и повседневной жизни.', img: '/img/watches.jpg' },
  { t: 'Наушники', d: 'Беспроводные вкладыши и полноразмерные модели.', img: '/img/audio.jpg' },
  { t: 'Аксессуары', d: 'Чехлы, защитные стёкла, кабели, зарядки и аккумуляторы.', img: '/img/accessories.jpg' },
]

const steps = [
  { icon: 'phone', n: '1', t: 'Зарегистрируйтесь', d: 'Укажите телефон или e-mail и подтвердите его кодом — это занимает минуту.' },
  { icon: 'box', n: '2', t: 'Выберите товар', d: 'Откроются каталог, фильтры, сравнение, избранное и корзина.' },
  { icon: 'truck', n: '3', t: 'Получите заказ', d: 'Курьер привезёт в выбранный интервал, вы проверите устройство и оплатите.' },
]

const terms = [
  { icon: 'truck', t: 'Доставка курьером', d: 'Выберите день и удобный интервал. Курьер сверит IMEI и серийный номер при вручении.' },
  { icon: 'store', t: 'Самовывоз', d: 'Заберите заказ в пункте выдачи — когда удобно, без ожидания курьера.' },
  { icon: 'card', t: 'Оплата', d: 'Картой онлайн, при получении картой или наличными. Бонусы и промокоды учитываются в корзине.' },
  { icon: 'shield', t: 'Гарантия и возврат', d: 'Срок гарантии указан у каждого товара, документы хранятся в личном кабинете.' },
]

const bento = [
  { c: 'blue', big: 'До оплаты', t: 'Осмотр при курьере', d: 'Проверьте и включите устройство при курьере, а платите только после этого.' },
  { c: 'yellow', big: '+992', t: 'Для Таджикистана', d: 'Регистрация по номеру телефона и e-mail.' },
  { c: 'green', big: '6 цифр', t: 'Код вместо ссылки', d: 'Подтверждение e-mail и сброс пароля по коду из письма.' },
  { c: 'orange', big: 'IMEI', t: 'Номер в заказе', d: 'Курьер сверяет его при вручении.' },
  { c: 'pink', big: '3 языка', t: 'Ваш язык', d: 'Русский, English, Тоҷикӣ — переключайте в шапке.' },
]

/** Свечение под курсором: запоминаем, где он над карточкой. */
function spot(e: PointerEvent<HTMLElement>) {
  const card = (e.target as HTMLElement).closest<HTMLElement>('.fx')
  if (!card) return
  const box = card.getBoundingClientRect()
  card.style.setProperty('--mx', `${e.clientX - box.left}px`)
  card.style.setProperty('--my', `${e.clientY - box.top}px`)
}

function Bento() {
  const { t } = useI18n()
  return (
    <div className="bento">
      {bento.map((b) => (
        <article key={b.c} className={`bento-tile bento-${b.c}`} data-rv>
          <p className="bento-big">{t(b.big)}</p>
          {b.c === 'blue' && <svg className="bento-ring" viewBox="0 0 200 200" aria-hidden="true"><circle cx="100" cy="100" r="78" fill="none" stroke="rgba(255,255,255,.35)" strokeWidth="26" /><circle cx="100" cy="100" r="78" fill="none" stroke="rgba(255,255,255,.7)" strokeWidth="26" strokeLinecap="round" strokeDasharray="340 490" transform="rotate(-90 100 100)" /></svg>}
          {b.c === 'green' && <span className="bento-dots" aria-hidden="true"><i /><i /></span>}
          {b.c === 'orange' && <span className="bento-bar" aria-hidden="true"><i /></span>}
          {b.c === 'pink' && <svg className="bento-shield" viewBox="0 0 48 48" aria-hidden="true"><path d="M24 4 8 10v12c0 10 7 18 16 22 9-4 16-12 16-22V10L24 4Z" fill="none" stroke="currentColor" strokeWidth="3" strokeLinejoin="round" /><path d="m16 24 6 6 11-12" fill="none" stroke="currentColor" strokeWidth="3" strokeLinecap="round" strokeLinejoin="round" /></svg>}
          <div className="bento-text"><h3>{t(b.t)}</h3><p>{t(b.d)}</p></div>
        </article>
      ))}
    </div>
  )
}

/** Появление блоков при прокрутке: то, что ниже экрана, «собирается» по мере приближения. */
function useReveal() {
  useEffect(() => {
    if (typeof IntersectionObserver === 'undefined') return
    if (typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches) return
    const io = new IntersectionObserver((entries) => {
      for (const e of entries) if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target) }
    }, { threshold: 0.12, rootMargin: '0px 0px -6% 0px' })
    document.querySelectorAll<HTMLElement>('[data-rv]').forEach((el) => {
      if (el.getBoundingClientRect().top < window.innerHeight * 0.9) return // уже на экране
      const idx = Array.from(el.parentElement?.children ?? []).filter((c) => c.hasAttribute('data-rv')).indexOf(el)
      el.style.setProperty('--d', `${(idx % 4) * 0.1}s`)
      el.classList.add('rv')
      io.observe(el)
    })
    return () => io.disconnect()
  }, [])
}

/** Видео и бегущие строки работают, только пока видны на экране: так страница не греет процессор. */
function usePauseOffscreen() {
  useEffect(() => {
    if (typeof IntersectionObserver === 'undefined') return
    const videos = Array.from(document.querySelectorAll<HTMLVideoElement>('.hero-video, .fd-video'))
    const marquees = document.querySelector<HTMLElement>('.marquees')
    const io = new IntersectionObserver((entries) => {
      for (const e of entries) {
        const v = e.target instanceof HTMLVideoElement ? e.target : null
        if (v) { if (e.isIntersecting) void v.play().catch(() => undefined); else v.pause() }
        else e.target.classList.toggle('off', !e.isIntersecting)
      }
    })
    videos.forEach((v) => io.observe(v))
    if (marquees) io.observe(marquees)
    return () => io.disconnect()
  }, [])
}

function Why() {
  const { t } = useI18n()
  return (
    <section className="container sect" aria-labelledby="h-why">
      <h2 id="h-why" data-rv>{t('Почему WeakStore')}</h2>
      <div className="why-cards" onPointerMove={spot}>
        {advantages.map((a, i) => (
          <div key={a.t} className="fx perk" data-rv>
            <span className="fx-mark" aria-hidden="true"><Icon name={a.icon} size={150} /></span>
            <span className="why-n" aria-hidden="true">{`0${i + 1}`}</span>
            <span className="fx-ic" aria-hidden="true"><Icon name={a.icon} size={28} /></span>
            <h3>{t(a.t)}</h3><p>{t(a.d)}</p>
          </div>
        ))}
      </div>
    </section>
  )
}

/** Для вошедших: тот же блок, плюс появление при прокрутке (у гостя его включает вся страница). */
function ShopperWhy() {
  useReveal()
  return <Why />
}

const fallbackCats = [
  { n: 'Смартфоны', to: '/catalog?cat=phones' },
  { n: 'Аксессуары', to: '/catalog?cat=accessories' },
]

function FreeDelivery() {
  const { t } = useI18n()
  return (
    <section className="container sect" aria-label={t('Бесплатная доставка')}>
      <div className="fd" data-rv>
        <div className="fd-text">
          <strong>{t('Бесплатная доставка')}</strong>
          <span className="fd-sub">{t('Курьером по Душанбе')}</span>
        </div>
        {/* фургон едет по дороге от магазина к дому; ролик склеен в бесконечную петлю */}
        <div className="fd-media">
          <video className="fd-video" autoPlay muted loop playsInline preload="metadata" poster="/img/delivery-poster.jpg" aria-label={`WeakStore → ${t('Ваш дом')}`} tabIndex={-1}>
            <source src="/img/delivery.mp4" type="video/mp4" />
          </video>
          <div className="fd-cloud"><b>0</b><small>{t('сомони')}</small></div>
        </div>
      </div>
    </section>
  )
}

function GuestHome() {
  const { t } = useI18n()
  useReveal()
  usePauseOffscreen()
  return (
    <>
      <section className="container hero-wrap" aria-label={t('Главная витрина')}>
        <div className="hero hero-guest">
          <video className="hero-video" autoPlay muted loop playsInline preload="metadata" poster="/img/hero-poster.jpg" aria-hidden="true" tabIndex={-1}><source src="/img/hero.mp4" type="video/mp4" /></video>
          <span className="hero-shade" aria-hidden="true" />
          <div className="hero-copy">
            <h1>{t('Технологии.')}<br />{t('Без компромиссов.')}</h1>
            <p>{t('Смартфоны и аксессуары для твоего ритма. Каталог и цены открываются после регистрации.')}</p>
            <div className="hero-actions">
              <Link to="/register" className="btn btn-white">{t('Зарегистрироваться')}</Link>
              <Link to="/login" className="btn btn-secondary">{t('Войти')}</Link>
            </div>
          </div>
        </div>
      </section>

      <div className="marquees"><Marquee /><Marquee reverse /></div>

      <section className="container sect" aria-labelledby="h-offer">
        <div className="sect-head" data-rv><h2 id="h-offer">{t('Что у нас есть')}</h2><span className="muted">{t('Полный каталог — после регистрации')}</span></div>
        <div className="offer">
          {offer.map((o) => (
            <div key={o.t} className="offer-item" data-rv style={{ backgroundImage: `linear-gradient(0deg, rgba(0,0,0,.78), rgba(0,0,0,.05) 65%), url(${o.img})` }}>
              <h3>{t(o.t)}</h3><p>{t(o.d)}</p>
            </div>
          ))}
        </div>
      </section>

      <section className="container sect" aria-labelledby="h-bento">
        <div className="sect-head" data-rv><h2 id="h-bento">{t('Всё нужное уже внутри')}</h2></div>
        <Bento />
      </section>

      <Why />

      <VideoShowcase id="h-vid-guest" />

      <section className="container sect" aria-labelledby="h-perks">
        <h2 id="h-perks" data-rv>{t('Что вы получите после регистрации')}</h2>
        <div className="perks" onPointerMove={spot}>
          {perks.map((x) => (
            <div key={x.t} className="fx perk" data-rv>
              <span className="fx-mark" aria-hidden="true"><Icon name={x.icon} size={150} /></span>
              <span className="fx-ic" aria-hidden="true"><Icon name={x.icon} size={28} /></span>
              <h3>{t(x.t)}</h3><p>{t(x.d)}</p>
            </div>
          ))}
        </div>
      </section>

      <section className="container sect" aria-labelledby="h-steps">
        <h2 id="h-steps" data-rv>{t('Как это работает')}</h2>
        <ol className="flow" onPointerMove={spot}>
          {steps.map((x) => (
            <li key={x.n} data-rv>
              <span className="flow-n" aria-hidden="true">{x.n}</span>
              <div className="fx flow-card">
                <span className="fx-mark" aria-hidden="true"><Icon name={x.icon} size={150} /></span>
                <h3>{t(x.t)}</h3><p>{t(x.d)}</p>
              </div>
            </li>
          ))}
        </ol>
      </section>

      <section className="container sect" aria-labelledby="h-terms">
        <h2 id="h-terms" data-rv>{t('Доставка, оплата и гарантия')}</h2>
        <div className="terms" onPointerMove={spot}>
          {terms.map((x) => (
            <div key={x.t} className="fx term" data-rv>
              <span className="term-art" aria-hidden="true"><i /><i /><span><Icon name={x.icon} size={34} /></span></span>
              <h3>{t(x.t)}</h3><p>{t(x.d)}</p>
            </div>
          ))}
        </div>
      </section>

      <FreeDelivery />

      <section className="container sect faq-wrap" aria-labelledby="h-faq">
        <div className="faq-side">
          <h2 id="h-faq" data-rv>{t('Частые вопросы')}</h2>
          <div className="faq-card" data-rv>
            <span className="faq-q" aria-hidden="true">?</span>
            {[['/delivery', 'truck', 'Доставка и оплата'], ['/warranty', 'shield', 'Гарантия и возврат'], ['/about', 'store', 'О нас']].map(([to, icon, label]) => (
              <Link key={to} to={to}><Icon name={icon} size={22} /><span>{t(label)}</span><i aria-hidden="true">→</i></Link>
            ))}
          </div>
        </div>
        <div className="faq">
          {faq.map((f, i) => (
            <details key={f.q} data-rv>
              <summary><span className="faq-n" aria-hidden="true">{`0${i + 1}`}</span><span className="faq-title">{t(f.q)}</span><span className="faq-plus" aria-hidden="true" /></summary>
              <p>{t(f.a)}</p>
            </details>
          ))}
        </div>
      </section>

      <section className="container sect" aria-label={t('Присоединяйтесь')}>
        <div className="cta" data-rv>
          <h2>{t('Готовы выбрать свой смартфон?')}</h2>
          <p>{t('Зарегистрируйтесь — и каталог откроется сразу.')}</p>
          <div className="hero-actions">
            <Link to="/register" className="btn btn-white">{t('Зарегистрироваться')}</Link>
            <Link to="/login" className="btn btn-secondary">{t('У меня уже есть аккаунт')}</Link>
          </div>
        </div>
      </section>
    </>
  )
}


export function HomePage() {
  const { t } = useI18n()
  const { user, status } = useAuth()
  const shopper = !!user
  const cats = useQuery({ queryKey: ['categories'], queryFn: catalogApi.categories, enabled: shopper })
  const top = (cats.data ?? []).filter((c) => !c.parentId)
  if (status === 'loading') return <div className="container" style={{ paddingTop: 64 }}><Skeleton variant="cards" /></div>
  if (!shopper) return <GuestHome />

  return (
    <>
      <section className="container sect" aria-labelledby="h-cats">
        <div className="sect-head"><h2 id="h-cats">{t('Категории')}</h2><Link to="/catalog" className="more">{t('Весь каталог →')}</Link></div>
        {cats.isLoading && <Skeleton variant="cards" />}
        {cats.isError && <p role="alert" className="muted">{t('Не удалось загрузить категории.')}</p>}
        {cats.isError && (
          <div className="cats">
            {fallbackCats.map((c) => (
              <Link key={c.to} to={c.to} className="cat" style={{ backgroundImage: `linear-gradient(0deg, rgba(0,0,0,.72), rgba(0,0,0,.05) 70%), url(${stockImage(c.n)})` }}>
                <span className="cat-name">{t(c.n)}</span>
                <span aria-hidden="true" className="cat-arrow">→</span>
              </Link>
            ))}
          </div>
        )}
        <div className="cats">
          {top.map((c) => (
            <Link key={c.id} to={`/catalog?cat=${c.slug}`} className="cat" style={{ backgroundImage: `linear-gradient(0deg, rgba(0,0,0,.72), rgba(0,0,0,.05) 70%), url(${stockImage(c.name)})` }}>
              <span className="cat-name">{t(c.name)}</span>
              <span aria-hidden="true" className="cat-arrow">→</span>
            </Link>
          ))}
        </div>
      </section>

      <Showcase />

      <FreeDelivery />

      <VideoShowcase />

      <ShopperWhy />
    </>
  )
}
