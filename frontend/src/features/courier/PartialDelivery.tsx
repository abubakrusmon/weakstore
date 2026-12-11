import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { money } from '@/shared/lib/format'
import { Button } from '@/shared/ui/Button'
import { CodeInput } from '@/shared/ui/CodeInput'
import { courierApi, photoMissing, type CourierOrder, type DeliveredItem, type CourierOrderItem } from './courierApi'
import { useI18n } from '@/shared/i18n/I18n'

export const codeLength = (o: CourierOrder) => o.codeLength ?? 6

/** Один товар может лежать в заказе несколькими строками (с разных складов) — для курьера это одна позиция. */
export function groupItems(items: CourierOrderItem[]) {
  const map = new Map<string, CourierOrderItem>()
  for (const i of items) {
    const prev = map.get(i.variantId)
    map.set(i.variantId, prev
      ? { ...prev, quantity: prev.quantity + i.quantity, lineTotal: prev.lineTotal == null ? undefined : prev.lineTotal + (i.lineTotal ?? 0) }
      : { ...i })
  }
  return [...map.values()]
}

type Props = {
  order: CourierOrder
  busy: boolean
  onSubmit: (data: { deliveredItems: DeliveredItem[]; reason: string; code: string; leftWithoutHandover?: boolean }) => void
  onCancel: () => void
}

export function PartialDelivery({ order, busy, onSubmit, onCancel }: Props) {
  const { t } = useI18n()
  const rows = groupItems(order.items)
  const attemptsLeft = order.codeAttemptsLeft
  const digits = codeLength(order)
  const [left, setLeft] = useState(false)
  const [given, setGiven] = useState<Record<string, number>>(() => Object.fromEntries(rows.map((r) => [r.variantId, r.quantity])))
  const [reason, setReason] = useState('')
  const [code, setCode] = useState('')
  const [tried, setTried] = useState(false)

  const total = rows.reduce((s, r) => s + r.quantity, 0)
  const delivered = rows.reduce((s, r) => s + given[r.variantId], 0)
  const problem = delivered === 0 ? t('Ничего не вручено — отметьте заказ как «не доставлен».')
    : delivered === total ? t('Отметьте, что клиент не взял: уберите галочку или уменьшите количество.')
    : reason.trim().length < 3 ? t('Укажите причину частичной доставки.')
    : code.length !== digits ? t('Введите {n}-значный код клиента.', { n: digits })
    : ''
  const noPhoto = photoMissing(order, 'partial', ...(left ? ['left_without_handover' as const] : []))

  const deliveredItems = rows.map((r) => ({ variantId: r.variantId, deliveredQuantity: given[r.variantId] }))
  // Сумму считает сервер: скидки и доставка учитываются так же, как при списании.
  const partial = delivered > 0 && delivered < total
  const preview = useQuery({
    queryKey: ['courier', 'partial-preview', order.id, deliveredItems],
    queryFn: () => courierApi.partialPreview(order.id, deliveredItems),
    enabled: partial, retry: false,
  })

  const submit = () => {
    setTried(true)
    if (!problem && !noPhoto) onSubmit({ deliveredItems, reason: reason.trim(), code, ...(left && { leftWithoutHandover: true }) })
  }

  return (
    <section className="cr-box cr-sheet" aria-label={t('Частичная доставка')}>
      <h2>{t('Доставлено частично')}</h2>
      <ul className="cr-items">
        {rows.map((r) => (
          <li key={r.variantId}>
            <label className="cr-check">
              <input type="checkbox" checked={given[r.variantId] > 0} aria-label={t('Вручено: {name}', { name: r.name })}
                onChange={(e) => setGiven({ ...given, [r.variantId]: e.target.checked ? r.quantity : 0 })} />
              <span>{r.name}<small>{r.sku} · {t('в заказе')} {r.quantity}</small></span>
            </label>
            <input className="cr-qty" type="number" inputMode="numeric" min={0} max={r.quantity} value={given[r.variantId]} aria-label={t('Сколько вручено: {name}', { name: r.name })}
              onChange={(e) => setGiven({ ...given, [r.variantId]: Math.max(0, Math.min(r.quantity, Math.trunc(Number(e.target.value)) || 0)) })} />
          </li>
        ))}
      </ul>
      <label className="cr-label" htmlFor="partial-why">{t('Причина (обязательно)')}</label>
      <textarea id="partial-why" className="cr-text" rows={3} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} placeholder={t('Например: клиент отказался от чехла')} />
      {partial && (
        <div className="cr-box cr-preview" role="status" aria-label={t('Пересчитанная сумма')}>
          {preview.isFetching && <p className="cr-muted">{t('Считаем сумму…')}</p>}
          {preview.isError && <p className="cr-muted">{messageOf(preview.error)}</p>}
          {preview.data && !preview.isFetching && (
            <dl className="cr-kv">
              <div><dt>{t('Сумма за вручённое')}</dt><dd>{money(preview.data.total)}</dd></div>
              {preview.data.refundAmount > 0 && <div><dt>{t('Вернётся клиенту')}</dt><dd>{money(preview.data.refundAmount)}</dd></div>}
              {preview.data.amountToCollect > 0 && <div className="strong"><dt>{t('Получить с клиента')}</dt><dd>{money(preview.data.amountToCollect)}</dd></div>}
            </dl>
          )}
        </div>
      )}
      <label className="cr-check"><input type="checkbox" checked={left} onChange={(e) => setLeft(e.target.checked)} /><span>{t('Оставил без передачи в руки')}</span></label>
      <p className="cr-muted">{t('Попросите клиента назвать {n}-значный код из письма на e-mail.', { n: digits })}{attemptsLeft != null && ` ${t('Осталось попыток: {n}.', { n: attemptsLeft })}`}</p>
      <CodeInput label={t('Код подтверждения')} value={code} onChange={setCode} length={digits} />
      {noPhoto && <p className="cr-err" role="alert">{t('Сначала сделайте фото вручения.')}</p>}
      {tried && problem && <p className="cr-err" role="alert">{problem}</p>}
      <div className="cr-row">
        <Button disabled={busy || noPhoto} onClick={submit}>{t('Подтвердить частичную доставку')}</Button>
        <Button variant="secondary" onClick={onCancel}>{t('Отмена')}</Button>
      </div>
    </section>
  )
}
