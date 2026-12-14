import { useState, type ReactNode } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { CodeInput } from '@/shared/ui/CodeInput'
import { money } from '@/shared/lib/format'
import { messageOf } from '@/features/auth/errors'
import { ApiError } from '@/shared/api/client'
import { courierApi, distanceLabel, dueState, hhmm, isFinished, mapsLink, photoMissing, stageLabel, type CourierOrder, type StatusAction, type StatusExtra } from './courierApi'
import { CallClient } from './CallClient'
import { DeliveryPhoto } from './DeliveryPhoto'
import { codeLength, groupItems, PartialDelivery } from './PartialDelivery'
import { LoadError, Loading } from './CourierUi'
import { useI18n } from '@/shared/i18n/I18n'
import { enqueue, optimistic } from './offline'
import { useAuth } from '@/features/auth/AuthContext'

type Panel = null | 'code' | 'partial' | 'fail' | 'serials'

const methodText = (o: CourierOrder) =>
  o.paymentMethod === 'Online' ? 'Оплачен онлайн' : o.paymentMethod === 'CashOnDelivery' ? 'Наличными курьеру' : 'Картой курьеру'

export function CourierOrderPage() {
  const { t } = useI18n()
  const { id = '' } = useParams()
  const qc = useQueryClient()
  const { user } = useAuth()
  const [panel, setPanel] = useState<Panel>(null)
  const [code, setCode] = useState('')
  const [reason, setReason] = useState('')
  const [serials, setSerials] = useState('')
  const [error, setError] = useState('')
  const [left, setLeft] = useState(false)

  const q = useQuery({ queryKey: ['courier', 'order', id], queryFn: () => courierApi.order(id), refetchInterval: 20_000, networkMode: 'always' })
  const done = (o: CourierOrder) => {
    setError(''); setPanel(null); setCode(''); setReason(''); setLeft(false)
    qc.setQueryData(['courier', 'order', id], o)
    void qc.invalidateQueries({ queryKey: ['courier', 'orders'] })
    void qc.invalidateQueries({ queryKey: ['courier', 'shift'] })
  }
  const run = useMutation({
    mutationFn: (fn: () => Promise<CourierOrder>) => fn(),
    networkMode: 'always',
    onSuccess: done,
    onError: (e) => setError(e instanceof ApiError && e.code === 'delivery_photo_required'
      ? t('Нужно фото вручения: сделайте снимок кнопкой «Сфотографировать» и повторите.')
      : messageOf(e)),
  })
  const act = (fn: () => Promise<CourierOrder>) => { setError(''); run.mutate(fn) }
  const setStatus = (s: StatusAction, extra: StatusExtra = {}) => act(async () => {
    try { return await courierApi.status(id, s, extra) } catch (e) {
      const current = qc.getQueryData<CourierOrder>(['courier', 'order', id])
      // Отказ сервера показываем как обычно; а вот без связи действие запоминаем и отправим позже.
      if (e instanceof ApiError || !user || !current) throw e
      enqueue({ userId: user.id, orderId: id, number: current.number, status: s, extra })
      return optimistic(current, s)
    }
  })

  if (!q.data) return q.isLoading ? <Loading /> : <LoadError error={q.error} onRetry={() => void q.refetch()} />
  const o = q.data
  const digits = codeLength(o)
  const finished = isFinished(o)
  const due = finished ? null : dueState(o.dueAt, Date.now(), t)
  const needPay = o.amountToCollect > 0 && !o.collectedMethod
  const route = mapsLink(o)
  const busy = run.isPending
  const serialsNeeded = o.items.reduce((n, i) => n + (i.serials?.length ?? 0), 0)
  const scanned = serials.split(/[\s,;]+/).filter(Boolean)
  const close = () => { setPanel(null); setError(''); setLeft(false) }
  const codeNeedsPhoto = photoMissing(o, 'delivered', ...(left ? ['left_without_handover' as const] : []))
  const failNeedsPhoto = photoMissing(o, 'failed')
  const noPhoto = <p className="cr-err" role="alert">{t('Сначала сделайте фото вручения.')}</p>

  // Этапы только для глаз: статус уже написан словами рядом с номером.
  const step = o.status === 'Delivered' || o.status === 'PartiallyDelivered' ? 5
    : o.status === 'OnTheWay' ? (o.arrivedAt ? 4 : 3) : o.status === 'PickedUp' ? 2 : o.status === 'AssignedToCourier' && o.acceptedAt ? 1 : 0

  let main: ReactNode = null
  if (!finished) {
    if (o.status === 'AssignedToCourier' && !o.acceptedAt) main = <Button full aria-busy={busy} disabled={busy} onClick={() => act(() => courierApi.accept(id))}>{t('Принять заказ')}</Button>
    else if (o.status === 'AssignedToCourier') main = <Button full aria-busy={busy} disabled={busy} onClick={() => (serialsNeeded ? setPanel('serials') : setStatus('picked_up'))}>{t('Забрал со склада')}</Button>
    else if (o.status === 'PickedUp') main = <Button full aria-busy={busy} disabled={busy} onClick={() => setStatus('on_the_way')}>{t('Выехал к клиенту')}</Button>
    else if (o.status === 'OnTheWay' && !o.arrivedAt) main = <Button full aria-busy={busy} disabled={busy} onClick={() => setStatus('arrived')}>{t('Я на месте')}</Button>
    else if (o.status === 'OnTheWay') main = <Button full aria-busy={busy} disabled={busy || needPay} onClick={() => setPanel('code')}>{t('Вручить заказ')}</Button>
  }

  return (
    <>
      <Link to="/courier" className="cr-back">← {t('К заказам')}</Link>
      <div className="cr-head">
        <h1 className="cr-h">№ {o.number}</h1>
        <span className={'cr-pill st-' + o.status}>{t(stageLabel(o))}</span>
      </div>
      {o.status !== 'NotDelivered' && o.status !== 'Cancelled' && (
        <ol className={'cr-steps' + (step === 5 ? ' done' : '')} aria-hidden="true">
          {[1, 2, 3, 4, 5].map((n) => <li key={n} className={n <= step ? 'on' : ''} />)}
        </ol>
      )}
      {q.isError && <LoadError error={q.error} onRetry={() => void q.refetch()} />}
      {due && <p className={'cr-due big ' + due.tone}>{o.slotFrom && <>{t('Окно')} {hhmm(o.slotFrom)}–{hhmm(o.slotTo)} · </>}{due.text}</p>}

      <section className="cr-box" aria-label={t('Куда ехать')}>
        <h2>{t('Адрес')}</h2>
        <p className="cr-big">{o.addressText ?? t('Адрес не указан')}</p>
        {o.distanceMeters != null && <p className="cr-muted">{t('До точки')} {distanceLabel(o.distanceMeters, t)}</p>}
        {o.comment && <p className="cr-comment">{t('Комментарий клиента:')} {o.comment}</p>}
        <div className="cr-row">
          {route && <a className="btn btn-secondary" href={route} target="_blank" rel="noopener noreferrer">{t('Построить маршрут')}</a>}
        </div>
      </section>

      <section className="cr-box" aria-label={t('Клиент')}>
        <h2>{t('Клиент')}</h2>
        <p className="cr-big">{o.contactName}</p>
        {o.contactPhone && <p className="cr-muted">{o.contactPhone}</p>}
        {!finished && <CallClient orderId={o.id} />}
      </section>

      <section className="cr-box" aria-label={t('Оплата')}>
        <h2>{t('Оплата')}</h2>
        <p className="cr-muted">{t(methodText(o))} · {t('итого')} {money(o.total)}</p>
        {needPay ? (
          <>
            <p className="cr-collect big">{t('Получить {sum}', { sum: money(o.amountToCollect) })}</p>
            {!finished && (
              <div className="cr-row">
                <Button variant="secondary" disabled={busy} onClick={() => act(() => courierApi.pay(id, 'cash'))}>{t('Получил наличными')}</Button>
                <Button variant="secondary" disabled={busy} onClick={() => act(() => courierApi.pay(id, 'card'))}>{t('Получил картой')}</Button>
              </div>
            )}
          </>
        ) : o.amountToCollect > 0 || o.collectedAmount != null ? <p className="cr-paid">{t('Получено:')} {money(o.collectedAmount ?? o.amountToCollect)}</p> : <p className="cr-paid">{t('Платить на месте ничего не нужно.')}</p>}
      </section>

      <section className="cr-box" aria-label={t('Состав заказа')}>
        <h2>{t('Состав')} ({o.itemsCount})</h2>
        <ul className="cr-items">
          {groupItems(o.items).map((i) => (
            <li key={i.variantId}>
              <span>{i.name}<small>{i.sku}{i.unitPrice != null && ` · ${money(i.unitPrice)} × ${i.quantity}`}</small></span>
              <b>{i.lineTotal != null ? money(i.lineTotal) : `× ${i.quantity}`}</b>
            </li>
          ))}
        </ul>
        {o.deliveryPrice != null && (
          <dl className="cr-kv">
            {!!o.discount && <div><dt>{t('Скидка')}</dt><dd>−{money(o.discount)}</dd></div>}
            <div><dt>{t('Доставка')}</dt><dd>{money(o.deliveryPrice)}</dd></div>
            <div className="strong"><dt>{t('К получению')}</dt><dd>{money(o.amountToCollect)}</dd></div>
          </dl>
        )}
      </section>

      <DeliveryPhoto order={o} />

      {error && <p className="cr-err" role="alert">{error}</p>}

      {panel === 'code' && (
        <section className="cr-box cr-sheet" aria-label={t('Код получения')}>
          <h2>{t('Код от клиента')}</h2>
          <p className="cr-muted">{t('Попросите клиента назвать {n}-значный код из письма на e-mail.', { n: digits })}{o.codeAttemptsLeft != null && ` ${t('Осталось попыток: {n}.', { n: o.codeAttemptsLeft })}`}</p>
          <div className={error ? 'cr-shake' : undefined}><CodeInput label={t('Код подтверждения')} value={code} onChange={setCode} length={digits} autoFocus /></div>
          <label className="cr-check"><input type="checkbox" checked={left} onChange={(e) => setLeft(e.target.checked)} /><span>{t('Оставил без передачи в руки')}</span></label>
          {codeNeedsPhoto && noPhoto}
          <div className="cr-row">
            <Button disabled={busy || codeNeedsPhoto || code.length !== digits} onClick={() => setStatus('delivered', { code, ...(left && { leftWithoutHandover: true }) })}>{t('Подтвердить вручение')}</Button>
            <Button variant="secondary" onClick={close}>{t('Отмена')}</Button>
          </div>
        </section>
      )}

      {panel === 'partial' && (
        <PartialDelivery order={o} busy={busy}
          onSubmit={(data) => setStatus('partial', data)} onCancel={close} />
      )}

      {panel === 'serials' && (
        <section className="cr-box cr-sheet" aria-label={t('Серийные номера')}>
          <h2>{t('IMEI и серийные номера')}</h2>
          <p className="cr-muted">{t('Перепишите или отсканируйте номера с коробок, по одному в строке. Нужно номеров: {n}.', { n: serialsNeeded })}</p>
          <textarea className="cr-text" rows={4} aria-label={t('IMEI и серийные номера')} value={serials} onChange={(e) => setSerials(e.target.value)} />
          <div className="cr-row">
            <Button disabled={busy || scanned.length < serialsNeeded} onClick={() => setStatus('picked_up', { serials: scanned })}>{t('Подтвердить получение')}</Button>
            <Button variant="secondary" onClick={close}>{t('Отмена')}</Button>
          </div>
        </section>
      )}

      {panel === 'fail' && (
        <section className="cr-box cr-sheet" aria-label={t('Причина недоставки')}>
          <h2>{t('Почему не доставлен?')}</h2>
          <label className="cr-label" htmlFor="why">{t('Причина')}</label>
          <textarea id="why" className="cr-text" rows={3} value={reason} onChange={(e) => setReason(e.target.value)} placeholder={t('Например: клиент не отвечает')} />
          {failNeedsPhoto && noPhoto}
          <div className="cr-row">
            <Button disabled={busy || failNeedsPhoto || reason.trim().length < 3} onClick={() => setStatus('failed', { reason: reason.trim() })}>{t('Отметить «не доставлен»')}</Button>
            <Button variant="secondary" onClick={close}>{t('Отмена')}</Button>
          </div>
        </section>
      )}

      {!finished && panel === null && (
        <div className="cr-actions">
          {main}
          {o.status === 'OnTheWay' && o.arrivedAt && <button type="button" className="cr-link" onClick={() => setPanel('partial')}>{t('Доставлено частично')}</button>}
          {o.status !== 'AssignedToCourier' || o.acceptedAt
            ? <button type="button" className="cr-link" onClick={() => setPanel('fail')}>{t('Не получилось доставить')}</button>
            : null}
        </div>
      )}
      {finished && <p className="cr-paid">{t('Заказ завершён.')}</p>}
    </>
  )
}
