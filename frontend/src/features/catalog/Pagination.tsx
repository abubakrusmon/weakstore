import { pageList } from './catalogParams'
import { useI18n } from '@/shared/i18n/I18n'

export function Pagination({ page, pages, onPage }: { page: number; pages: number; onPage: (p: number) => void }) {
  const { t } = useI18n()
  if (pages <= 1) return null
  return (
    <nav className="pager" aria-label={t('Страницы')}>
      <button type="button" disabled={page <= 1} onClick={() => onPage(page - 1)} aria-label={t('Предыдущая страница')}>←</button>
      {pageList(page, pages).map((p, i) =>
        p === '…'
          ? <span key={`e${i}`} className="pager-gap" aria-hidden="true">…</span>
          : <button key={p} type="button" aria-current={p === page ? 'page' : undefined} aria-label={t('Страница {n}', { n: p })} onClick={() => onPage(p)}>{p}</button>)}
      <button type="button" disabled={page >= pages} onClick={() => onPage(page + 1)} aria-label={t('Следующая страница')}>→</button>
    </nav>
  )
}
