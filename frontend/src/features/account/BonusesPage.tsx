import { useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { cartApi } from '@/features/cart/cartApi'
import { dateTime } from '@/shared/lib/format'
import { Skeleton } from '@/shared/ui/Skeleton'
import { useI18n } from '@/shared/i18n/I18n'

const typeRu: Record<string, string> = { Accrual: 'Начисление', Spend: 'Списание', Expire: 'Сгорание', Refund: 'Возврат', Manual: 'Корректировка' }

export function BonusesPage() {
  const { t } = useI18n()
  const q = useQuery({ queryKey: ['bonuses'], queryFn: cartApi.bonuses, retry: false })
  if (q.isPending) return <Skeleton variant="list" />
  if (q.isError) return <p role="alert" className="form-error">{messageOf(q.error)}</p>
  const b = q.data
  if (!b.isEnabled) return <p>{t('Бонусная программа сейчас отключена.')}</p>
  return (
    <>
      <div className="acc-balance">
        <div><span className="acc-sub">{t('Ваш баланс')}</span><strong>{t('{n} бонусов', { n: b.balance })}</strong></div>
        <p className="acc-sub">{t('1 бонус = 1 сомони. Начисляем {a}% за доставленный заказ, можно оплатить до {m}% покупки. Срок жизни бонусов — {d} дн.', { a: b.accrualPercent, m: b.maxSpendPercent, d: b.lifetimeDays })}</p>
        {b.expiringSoon > 0 && b.expiringAt && <p role="status">{t('Скоро сгорит {n} бонусов — до {d}.', { n: b.expiringSoon, d: dateTime(b.expiringAt) })}</p>}
      </div>
      <h2>{t('История')}</h2>
      {b.transactions.length === 0 ? <p>{t('Операций пока нет.')}</p> : (
        <ul className="acc-list" aria-label={t('История бонусов')}>
          {b.transactions.map((tx) => (
            <li key={tx.id} className="acc-card">
              <div><strong>{t(typeRu[tx.type] ?? tx.type)}</strong><div className="acc-sub">{tx.comment ?? ''} {dateTime(tx.createdAt)}</div></div>
              <strong>{tx.amount > 0 ? `+${tx.amount}` : tx.amount}</strong>
            </li>
          ))}
        </ul>
      )}
    </>
  )
}
