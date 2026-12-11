import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { ApiError } from '@/shared/api/client'
import { messageOf } from '@/features/auth/errors'
import { courierApi, distanceLabel, dushanbeTime, hhmm, mapsLink, routeLink, type RouteStop } from './courierApi'
import { LoadError, Loading } from './CourierUi'
import { useI18n } from '@/shared/i18n/I18n'
import { Empty } from '@/shared/ui/Empty'

export function CourierRoutePage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  // Черновик порядка: пока он не сохранён, фоновое обновление маршрута его не перетирает.
  const [draft, setDraft] = useState<string[] | null>(null)
  const q = useQuery({ queryKey: ['courier', 'route'], queryFn: courierApi.route, refetchInterval: 60_000 })
  const save = useMutation({
    mutationFn: courierApi.setRouteOrder,
    networkMode: 'always',
    onSuccess: (route) => { setDraft(null); qc.setQueryData(['courier', 'route'], route) },
    onError: (e) => {
      if (e instanceof ApiError && e.code === 'route_mismatch') { setDraft(null); void qc.invalidateQueries({ queryKey: ['courier', 'route'] }) }
    },
  })

  if (!q.data) return q.isLoading ? <Loading /> : <LoadError error={q.error} onRetry={() => void q.refetch()} />

  const byId = new Map(q.data.stops.map((s) => [s.orderId, s]))
  const serverIds = q.data.stops.map((s) => s.orderId)
  // Если набор заказов изменился, черновик больше не годится.
  const ids = draft && draft.length === serverIds.length && draft.every((id) => byId.has(id)) ? draft : serverIds
  const dirty = ids.some((id, i) => id !== serverIds[i])
  const stops = ids.map((id) => byId.get(id) as RouteStop)
  const link = routeLink(stops)

  const move = (index: number, by: -1 | 1) => {
    const next = [...ids]
    ;[next[index], next[index + by]] = [next[index + by], next[index]]
    save.reset()
    setDraft(next)
  }

  return (
    <>
      <h1 className="cr-h">{t('Маршрут')}</h1>
      {q.isError && <LoadError error={q.error} onRetry={() => void q.refetch()} />}
      {stops.length === 0 ? <Empty icon="orders">{t('Активных заказов нет.')}</Empty> : (
        <>
          <p className="cr-muted">
            {q.data.isManual ? t('Порядок задан вами.') : t('Порядок подобран автоматически.')}
            {q.data.distanceSource === 'straight' && ` ${t('Расстояния посчитаны по прямой.')}`}
          </p>
          {link && <a className="btn btn-secondary btn-full" href={link} target="_blank" rel="noopener noreferrer">{t('Открыть маршрут в картах')}</a>}
          <ol className="cr-list cr-route">
            {stops.map((s, i) => {
              const point = mapsLink(s)
              return (
                <li key={s.orderId} className="cr-card" aria-label={t('Точка {i}: заказ {number}', { i: i + 1, number: s.number })}>
                  <div className="cr-card-top">
                    <strong>{i + 1}. <Link to={`/courier/orders/${s.orderId}`}>№ {s.number}</Link></strong>
                    {s.isLate && !dirty && <span className="cr-pill late">{t('опаздываете')}</span>}
                  </div>
                  <p className="cr-addr">{s.addressText ?? t('Адрес не указан')}</p>
                  <div className="cr-meta">
                    {s.slotFrom && <span>{t('Окно')} {hhmm(s.slotFrom)}–{hhmm(s.slotTo)}</span>}
                    {!dirty && <span>{t('Прибытие')} ≈ {dushanbeTime(s.etaAt)}</span>}
                    {!dirty && s.distanceFromPreviousMeters != null && <span>{distanceLabel(s.distanceFromPreviousMeters, t)} {i === 0 ? t('от вас') : t('от прошлой точки')}</span>}
                  </div>
                  <div className="cr-row">
                    <Button variant="secondary" disabled={i === 0 || save.isPending} aria-label={t('Выше: заказ {number}', { number: s.number })} onClick={() => move(i, -1)}>{t('↑ Выше')}</Button>
                    <Button variant="secondary" disabled={i === stops.length - 1 || save.isPending} aria-label={t('Ниже: заказ {number}', { number: s.number })} onClick={() => move(i, 1)}>{t('↓ Ниже')}</Button>
                  </div>
                  {point && <a className="cr-back" href={point} target="_blank" rel="noopener noreferrer">{t('Точка в картах')}</a>}
                </li>
              )
            })}
          </ol>
          {save.isError && <p className="cr-err" role="alert">{messageOf(save.error)}</p>}
          {dirty ? (
            <>
              <p className="cr-muted">{t('Время и расстояния пересчитаются после сохранения.')}</p>
              <div className="cr-row">
                <Button aria-busy={save.isPending} disabled={save.isPending} onClick={() => save.mutate(ids)}>{t('Сохранить порядок')}</Button>
                <Button variant="secondary" disabled={save.isPending} onClick={() => { setDraft(null); save.reset() }}>{t('Отменить изменения')}</Button>
              </div>
            </>
          ) : q.data.isManual && (
            <Button variant="secondary" full disabled={save.isPending} onClick={() => save.mutate([])}>{t('Вернуть автоматический порядок')}</Button>
          )}
        </>
      )}
    </>
  )
}
