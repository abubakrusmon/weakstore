import { useEffect, useState } from 'react'

const QUERY = '(max-width: 640px)'
const read = () => (typeof window.matchMedia === 'function' ? window.matchMedia(QUERY).matches : false)

/** Телефонный экран: на нём вместо меню-бургера — нижняя панель вкладок. */
export function usePhone() {
  const [phone, setPhone] = useState(read)
  useEffect(() => {
    if (typeof window.matchMedia !== 'function') return
    const m = window.matchMedia(QUERY)
    const on = () => setPhone(m.matches)
    m.addEventListener?.('change', on)
    return () => m.removeEventListener?.('change', on)
  }, [])
  return phone
}
