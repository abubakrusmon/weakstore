import type { ReactNode } from 'react'
import { Icon } from '@/features/admin/icons'
import './ui.css'

/** Пустое состояние: значок и короткая подпись вместо голой строки. */
export function Empty({ children, icon = 'box' }: { children: ReactNode; icon?: string }) {
  return (
    <div className="nil">
      <span className="nil-ic"><Icon name={icon} size={24} /></span>
      <p>{children}</p>
    </div>
  )
}
