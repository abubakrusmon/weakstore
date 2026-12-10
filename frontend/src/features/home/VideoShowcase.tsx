import { useEffect, useRef } from 'react'
import { useI18n } from '@/shared/i18n/I18n'

/** Ролики «в деле». Файлы лежат в public/video: review-N.mp4 и обложка review-N.jpg. */
const videos = [
  { id: 1, wide: false },
  { id: 2, wide: true },
  { id: 3, wide: false },
  { id: 4, wide: false },
  { id: 5, wide: false },
]

/** Ролик, у которого сейчас включён звук: звучит всегда только один. */
let sounding: HTMLVideoElement | null = null

function VideoCard({ id, wide, label, copy = false }: { id: number; wide: boolean; label: string; copy?: boolean }) {
  const ref = useRef<HTMLVideoElement>(null)

  const play = () => void ref.current?.play().catch(() => undefined)

  // По умолчанию ролик крутится без звука, но только пока он виден на экране.
  useEffect(() => {
    const v = ref.current
    if (!v || typeof IntersectionObserver === 'undefined') return
    v.muted = true
    const observer = new IntersectionObserver(([entry]) => {
      if (entry?.isIntersecting) play()
      else {
        v.muted = true
        v.pause()
      }
    })
    observer.observe(v)
    return () => observer.disconnect()
  }, [])

  /** Начинает ролик сначала и со звуком. */
  const restart = () => {
    const v = ref.current
    if (!v) return
    if (sounding && sounding !== v) sounding.muted = true
    sounding = v
    v.currentTime = 0
    // Пока посетитель ни разу не нажал на страницу, браузер не даёт включить звук и останавливает ролик.
    if (navigator.userActivation?.hasBeenActive !== false) v.muted = false
    play()
  }

  return (
    <div
      className={`vc${wide ? ' wide' : ''}`}
      aria-hidden={copy || undefined}
      onPointerEnter={(e) => { if (e.pointerType === 'mouse') restart() }}
      onPointerLeave={(e) => { if (e.pointerType === 'mouse' && ref.current) ref.current.muted = true }}
    >
      {/* Кнопок нет: звук включается наведением курсора, а на телефоне нажатием. */}
      <video
        ref={ref}
        className="vc-video"
        preload="none"
        muted
        loop
        playsInline
        poster={`/video/review-${id}.jpg`}
        onClick={() => { if (ref.current?.muted) restart() }}
        aria-label={label}
      >
        <source src={`/video/review-${id}.mp4`} type="video/mp4" />
      </video>
    </div>
  )
}

/** В конце круга лента прыгает с копий обратно на первый набор, поэтому передаём ему то же место в ролике. */
function syncCopies(track: HTMLElement) {
  const all = track.querySelectorAll('video')
  videos.forEach((_, i) => {
    const original = all[i]
    const copy = all[i + videos.length]
    if (original && copy) original.currentTime = copy.currentTime
  })
}

export function VideoShowcase({ id = 'h-vid' }: { id?: string }) {
  const { t } = useI18n()
  return (
    <section className="container sect" aria-labelledby={id}>
      <div className="sect-head"><h2 id={id}>{t('Смотрите в деле')}</h2><span className="muted">{t('Короткие ролики о WeakStore')}</span></div>
      <div className="vc-row">
        {/* Лента крутится по кругу, поэтому ролики идут дважды: за первым набором сразу начинается второй. */}
        <div className="vc-track" onAnimationIteration={(e) => syncCopies(e.currentTarget)}>
          {[false, true].map((copy) => videos.map((v) => <VideoCard key={`${v.id}-${copy}`} id={v.id} wide={v.wide} copy={copy} label={`${t('Видео')} ${v.id}`} />))}
        </div>
      </div>
    </section>
  )
}
