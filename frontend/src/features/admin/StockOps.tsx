import { useState, type FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/AuthContext'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Select } from '@/shared/ui/Select'
import { useI18n } from '@/shared/i18n/I18n'
import type { StockRow, Warehouse } from './adminApi'
import { opsApi, parseSerials } from './opsApi'

type Op = 'receive' | 'writeoff' | 'transfer' | 'inventory'

/** Операции по строке склада: приход, списание, перемещение, пересчёт. */
export function StockOps({ r, warehouses }: { r: StockRow; warehouses: Warehouse[] }) {
  const { t } = useI18n()
  const { can } = useAuth()
  const qc = useQueryClient()
  const [op, setOp] = useState<Op | null>(null)
  const [qty, setQty] = useState('')
  const [imei, setImei] = useState('')
  const [reason, setReason] = useState('')
  const [target, setTarget] = useState('')

  const serials = parseSerials(imei)
  // Если введены номера, количество берём по ним.
  const n = serials.length > 0 && op !== 'inventory' ? serials.length : Number(qty)
  const valid = op === 'inventory' ? qty !== '' : n > 0 && (op !== 'writeoff' || !!reason.trim()) && (op !== 'transfer' || !!target)

  const close = () => { setOp(null); setQty(''); setImei(''); setReason(''); setTarget('') }
  const m = useMutation({
    mutationFn: () => {
      const move = { variantId: r.variantId, quantity: n, serials: serials.length > 0 ? serials : null }
      if (op === 'writeoff') return opsApi.writeOff({ ...move, warehouseId: r.warehouseId, reason: reason.trim() })
      if (op === 'transfer') return opsApi.transfer({ ...move, fromWarehouseId: r.warehouseId, toWarehouseId: target })
      if (op === 'inventory') return opsApi.inventory(r.warehouseId, r.variantId, n)
      return opsApi.receive({ ...move, warehouseId: r.warehouseId, reason: reason.trim() || 'Приход через панель' })
    },
    onSuccess: () => { close(); void qc.invalidateQueries({ queryKey: ['adm-stock'] }) },
  })
  const open = (next: Op) => { m.reset(); close(); setOp(next) }

  if (!op) {
    return (
      <span className="adm-inline">
        {can('stock.adjust') && <button type="button" className="adm-linkbtn" onClick={() => open('receive')} aria-label={t('Приход {sku}', { sku: r.sku })}>{t('+ Приход')}</button>}
        {can('stock.adjust') && <button type="button" className="adm-linkbtn" onClick={() => open('writeoff')} aria-label={t('Списание {sku}', { sku: r.sku })}>{t('Списать')}</button>}
        {can('stock.adjust') && warehouses.length > 1 && <button type="button" className="adm-linkbtn" onClick={() => open('transfer')} aria-label={t('Перемещение {sku}', { sku: r.sku })}>{t('Переместить')}</button>}
        {can('stock.inventory') && <button type="button" className="adm-linkbtn" onClick={() => open('inventory')} aria-label={t('Пересчёт {sku}', { sku: r.sku })}>{t('Пересчёт')}</button>}
      </span>
    )
  }

  const submit = (e: FormEvent) => { e.preventDefault(); if (valid) m.mutate() }
  return (
    <form className="adm-op" onSubmit={submit}>
      <input aria-label={t('Количество {sku}', { sku: r.sku })} placeholder={op === 'inventory' ? t('Фактически на полке') : t('Количество')}
        inputMode="numeric" value={serials.length > 0 && op !== 'inventory' ? String(serials.length) : qty} onChange={(e) => setQty(e.target.value.replace(/\D/g, ''))} />
      {op !== 'inventory' && <textarea rows={2} aria-label={t('IMEI / серийные номера')} placeholder={t('IMEI, если товар с номерами')} value={imei} onChange={(e) => setImei(e.target.value)} />}
      {(op === 'receive' || op === 'writeoff') && <input aria-label={t('Причина')} placeholder={op === 'writeoff' ? t('Причина (обязательно)') : t('Причина')} value={reason} onChange={(e) => setReason(e.target.value)} />}
      {op === 'transfer' && (
        <Select aria-label={t('На какой склад')} value={target} onChange={(e) => setTarget(e.target.value)}>
          <option value="">{t('На какой склад')}</option>
          {warehouses.filter((w) => w.id !== r.warehouseId).map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}
        </Select>
      )}
      <span className="adm-inline">
        <Button type="submit" disabled={!valid || m.isPending}>{t('ОК')}</Button>
        <button type="button" className="adm-linkbtn" onClick={close}>{t('Отмена')}</button>
      </span>
      {m.isError && <span role="alert" className="field-error">{messageOf(m.error)}</span>}
    </form>
  )
}

/** Где сейчас телефон с этим IMEI. */
export function SerialSearch() {
  const { t } = useI18n()
  const [number, setNumber] = useState('')
  const m = useMutation({ mutationFn: opsApi.findSerial })
  return (
    <form className="adm-filters" onSubmit={(e) => { e.preventDefault(); if (number.trim()) m.mutate(number.trim()) }}>
      <input aria-label={t('Найти по IMEI')} placeholder={t('Найти по IMEI')} value={number} onChange={(e) => setNumber(e.target.value)} />
      <Button type="submit" variant="secondary" disabled={m.isPending}>{t('Найти номер')}</Button>
      {m.data && <span role="status">{m.data.number} — {t(serialStatus[m.data.status] ?? m.data.status)}</span>}
      {m.isError && <span role="alert" className="field-error">{messageOf(m.error)}</span>}
    </form>
  )
}

const serialStatus: Record<string, string> = { InStock: 'На складе', Reserved: 'В резерве', Sold: 'Продан', WrittenOff: 'Списан' }
