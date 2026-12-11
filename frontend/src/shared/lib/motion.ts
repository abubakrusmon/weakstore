import { useEffect, useRef, useState, type RefObject } from 'react'

/**
 * Можно ли двигать что-то из кода. Спрашиваем именно «движение разрешено»: если браузер
 * (или тестовое окружение) этого не говорит, всё происходит мгновенно.
 */
export const motionAllowed = () =>
  typeof window !== 'undefined' && typeof window.matchMedia === 'function'
  && window.matchMedia('(prefers-reduced-motion: no-preference)').matches

/** Доля набега счётчика от 0 до 1. Набегает один раз, при появлении; позже значение показывается сразу. */
export function useCountUp(animate: boolean, ms = 500) {
  const [part, setPart] = useState(() => (animate && motionAllowed() ? 0 : 1))
  useEffect(() => {
    if (part === 1) return
    let frame = 0
    let start: number | null = null
    const step = (now: number) => {
      start ??= now
      const k = Math.min(1, (now - start) / ms)
      setPart(1 - (1 - k) ** 3)
      if (k < 1) frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
    // Запускается только при появлении.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])
  return part
}

/** Держит исчезающее содержимое на экране ещё `ms`, чтобы было что анимировать при закрытии. */
export function usePresence<T>(value: T, ms = 160) {
  const last = useRef(value)
  const [, redraw] = useState(0)
  if (value || !motionAllowed()) last.current = value
  useEffect(() => {
    if (value || !last.current) return
    const id = window.setTimeout(() => { last.current = value; redraw((n) => n + 1) }, ms)
    return () => window.clearTimeout(id)
  }, [value, ms])
  return { shown: last.current, leaving: !value && !!last.current }
}

/** Подсветка выбранной кнопки в .adm-seg переезжает: ширины разные, поэтому меряем. */
export function useSegments(ref: RefObject<HTMLElement | null>) {
  useEffect(() => {
    const root = ref.current
    if (!root) return
    const place = () => root.querySelectorAll<HTMLElement>('.adm-seg').forEach((seg) => {
      const on = seg.querySelector<HTMLElement>(':scope > .on')
      seg.classList.toggle('has-pill', !!on?.offsetWidth)
      if (!on?.offsetWidth) return
      for (const [name, value] of [['--x', on.offsetLeft], ['--y', on.offsetTop], ['--w', on.offsetWidth], ['--h', on.offsetHeight]] as const)
        seg.style.setProperty(name, `${value}px`)
    })
    place()
    const watch = new MutationObserver(place)
    watch.observe(root, { subtree: true, childList: true, attributes: true, attributeFilter: ['class'] })
    window.addEventListener('resize', place)
    document.fonts?.addEventListener('loadingdone', place)
    return () => {
      watch.disconnect()
      window.removeEventListener('resize', place)
      document.fonts?.removeEventListener('loadingdone', place)
    }
  }, [ref])
}
