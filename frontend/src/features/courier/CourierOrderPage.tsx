import { useState, type ReactNode } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { CodeInput } from '@/shared/ui/CodeInput'
import { money } from '@/shared/lib/format'
import { messageOf } from '@/features/auth/errors'
import { courierApi, distanceLabel, dueState, hhmm, isFinished, mapsLink, stageLabel, type CourierOrder, type StatusAction } from './courierApi'

type Panel = null | 'code' | 'fail'

const methodText = (o: CourierOrder) =>
  o.paymentMethod === 'Online' ? 'Оплачен онлайн' : o.paymentMethod === 'CashOnDelivery' ? 'Наличными курьеру' : 'Картой курьеру'

export function CourierOrderPage() {
  const { id = '' } = useParams()
  const qc = useQueryClient()
  const [panel, setPanel] = useState<Panel>(null)
  const [code, setCode] = useState('')
  const [reason, setReason] = useState('')
  const [error, setError] = useState('')

  const q = useQuery({ queryKey: ['courier', 'order', id], queryFn: () => courierApi.order(id), refetchInterval: 20_000 })
  const done = (o: CourierOrder) => {
    setError(''); setPanel(null); setCode(''); setReason('')
    qc.setQueryData(['courier', 'order', id], o)
    void qc.invalidateQueries({ queryKey: ['courier', 'orders'] })
    void qc.invalidateQueries({ queryKey: ['courier', 'shift'] })
  }
  const run = useMutation({
    mutationFn: (fn: () => Promise<CourierOrder>) => fn(),
    onSuccess: done,
    onError: (e) => setError(messageOf(e)),
  })
  const act = (fn: () => Promise<CourierOrder>) => { setError(''); run.mutate(fn) }
  const setStatus = (s: StatusAction, extra = {}) => act(() => courierApi.status(id, s, extra))

  if (q.isLoading) return <p className="cr-muted" role="status">Загрузка…</p>
  if (q.isError || !q.data) return <p className="cr-err" role="alert">{messageOf(q.error)}</p>
  const o = q.data
  const finished = isFinished(o)
  const due = finished ? null : dueState(o.dueAt)
  const needPay = o.amountToCollect > 0 && !o.collectedMethod
  const route = mapsLink(o)
  const busy = run.isPending

  let main: ReactNode = null
  if (!finished) {
    if (o.status === 'AssignedToCourier' && !o.acceptedAt) main = <Button full disabled={busy} onClick={() => act(() => courierApi.accept(id))}>Принять заказ</Button>
    else if (o.status === 'AssignedToCourier') main = <Button full disabled={busy} onClick={() => setStatus('picked_up')}>Забрал со склада</Button>
    else if (o.status === 'PickedUp') main = <Button full disabled={busy} onClick={() => setStatus('on_the_way')}>Выехал к клиенту</Button>
    else if (o.status === 'OnTheWay' && !o.arrivedAt) main = <Button full disabled={busy} onClick={() => setStatus('arrived')}>Я на месте</Button>
    else if (o.status === 'OnTheWay') main = <Button full disabled={busy || needPay} onClick={() => setPanel('code')}>Вручить заказ</Button>
  }

  return (
    <>
      <Link to="/courier" className="cr-back">← К заказам</Link>
      <div className="cr-head">
        <h1 className="cr-h">№ {o.number}</h1>
        <span className={'cr-pill st-' + o.status}>{stageLabel(o)}</span>
      </div>
      {due && <p className={'cr-due big ' + due.tone}>{o.slotFrom && <>Окно {hhmm(o.slotFrom)}–{hhmm(o.slotTo)} · </>}{due.text}</p>}

      <section className="cr-box" aria-label="Куда ехать">
        <h2>Адрес</h2>
        <p className="cr-big">{o.addressText ?? 'Адрес не указан'}</p>
        {o.distanceMeters != null && <p className="cr-muted">До точки {distanceLabel(o.distanceMeters)}</p>}
        {o.comment && <p className="cr-comment">Комментарий клиента: {o.comment}</p>}
        <div className="cr-row">
          {route && <a className="btn btn-secondary" href={route} target="_blank" rel="noopener noreferrer">Построить маршрут</a>}
          {o.contactPhone && !finished && <a className="btn btn-secondary" href={`tel:${o.contactPhone}`}>Позвонить</a>}
        </div>
      </section>

      <section className="cr-box" aria-label="Клиент">
        <h2>Клиент</h2>
        <p className="cr-big">{o.contactName}</p>
        {o.contactPhone && <p className="cr-muted">{o.contactPhone}</p>}
      </section>

      <section className="cr-box" aria-label="Оплата">
        <h2>Оплата</h2>
        <p className="cr-muted">{methodText(o)} · итого {money(o.total)}</p>
        {needPay ? (
          <>
            <p className="cr-collect big">Получить {money(o.amountToCollect)}</p>
            {!finished && (
              <div className="cr-row">
                <Button variant="secondary" disabled={busy} onClick={() => act(() => courierApi.pay(id, 'cash'))}>Получил наличными</Button>
                <Button variant="secondary" disabled={busy} onClick={() => act(() => courierApi.pay(id, 'card'))}>Получил картой</Button>
              </div>
            )}
          </>
        ) : o.amountToCollect > 0 ? <p className="cr-paid">Получено: {money(o.collectedAmount ?? o.amountToCollect)}</p> : <p className="cr-paid">Платить на месте ничего не нужно.</p>}
      </section>

      <section className="cr-box" aria-label="Состав заказа">
        <h2>Состав ({o.itemsCount})</h2>
        <ul className="cr-items">
          {o.items.map((i) => (
            <li key={i.variantId}><span>{i.name}<small>{i.sku}</small></span><b>× {i.quantity}</b></li>
          ))}
        </ul>
      </section>

      {error && <p className="cr-err" role="alert">{error}</p>}

      {panel === 'code' && (
        <section className="cr-box cr-sheet" aria-label="Код получения">
          <h2>Код от клиента</h2>
          <p className="cr-muted">Попросите клиента назвать 6-значный код из SMS.{o.codeAttemptsLeft != null && ` Осталось попыток: ${o.codeAttemptsLeft}.`}</p>
          <CodeInput label="Код подтверждения" value={code} onChange={setCode} autoFocus />
          <div className="cr-row">
            <Button disabled={busy || code.length !== 6} onClick={() => setStatus('delivered', { code })}>Подтвердить вручение</Button>
            <Button variant="secondary" onClick={() => { setPanel(null); setError('') }}>Отмена</Button>
          </div>
        </section>
      )}

      {panel === 'fail' && (
        <section className="cr-box cr-sheet" aria-label="Причина недоставки">
          <h2>Почему не доставлен?</h2>
          <label className="cr-label" htmlFor="why">Причина</label>
          <textarea id="why" className="cr-text" rows={3} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Например: клиент не отвечает" />
          <div className="cr-row">
            <Button disabled={busy || reason.trim().length < 3} onClick={() => setStatus('failed', { reason: reason.trim() })}>Отметить «не доставлен»</Button>
            <Button variant="secondary" onClick={() => { setPanel(null); setError('') }}>Отмена</Button>
          </div>
        </section>
      )}

      {!finished && panel === null && (
        <div className="cr-actions">
          {main}
          {o.status !== 'AssignedToCourier' || o.acceptedAt
            ? <button type="button" className="cr-link" onClick={() => setPanel('fail')}>Не получилось доставить</button>
            : null}
        </div>
      )}
      {finished && <p className="cr-paid">Заказ завершён{o.deliveredAt ? '' : '.'}</p>}
    </>
  )
}
