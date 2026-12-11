import { useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { cartApi } from '@/features/cart/cartApi'
import { dateTime } from '@/shared/lib/format'
import { Skeleton } from '@/shared/ui/Skeleton'

const typeRu: Record<string, string> = { Accrual: 'Начисление', Spend: 'Списание', Expire: 'Сгорание', Refund: 'Возврат', Manual: 'Корректировка' }

export function BonusesPage() {
  const q = useQuery({ queryKey: ['bonuses'], queryFn: cartApi.bonuses, retry: false })
  if (q.isPending) return <Skeleton variant="list" />
  if (q.isError) return <p role="alert" className="form-error">{messageOf(q.error)}</p>
  const b = q.data
  if (!b.isEnabled) return <p>Бонусная программа сейчас отключена.</p>
  return (
    <>
      <div className="acc-balance">
        <div><span className="acc-sub">Ваш баланс</span><strong>{b.balance} бонусов</strong></div>
        <p className="acc-sub">1 бонус = 1 сомони. Начисляем {b.accrualPercent}% за доставленный заказ, можно оплатить до {b.maxSpendPercent}% покупки. Срок жизни бонусов — {b.lifetimeDays} дн.</p>
        {b.expiringSoon > 0 && b.expiringAt && <p role="status">Скоро сгорит {b.expiringSoon} бонусов — до {dateTime(b.expiringAt)}.</p>}
      </div>
      <h2>История</h2>
      {b.transactions.length === 0 ? <p>Операций пока нет.</p> : (
        <ul className="acc-list" aria-label="История бонусов">
          {b.transactions.map((t) => (
            <li key={t.id} className="acc-card">
              <div><strong>{typeRu[t.type] ?? t.type}</strong><div className="acc-sub">{t.comment ?? ''} {dateTime(t.createdAt)}</div></div>
              <strong>{t.amount > 0 ? `+${t.amount}` : t.amount}</strong>
            </li>
          ))}
        </ul>
      )}
    </>
  )
}
