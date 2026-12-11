import { useState, type FormEvent } from 'react'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { dateTime } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { marketingApi, type Banner, type BannerInput } from './marketingApi'
import { useCrud } from './useCrud'
import { Check, FormActions, FormError, fromLocalInput, QueryState, toLocalInput } from './ui'
import { Empty } from '@/shared/ui/Empty'

function Form({ item, busy, error, onSave, onCancel, onError }: {
  item: Banner | null; busy: boolean; error: string
  onSave: (v: BannerInput) => void; onCancel: () => void; onError: (m: string) => void
}) {
  const { t } = useI18n()
  const [title, setTitle] = useState(item?.title ?? '')
  const [imageUrl, setImage] = useState(item?.imageUrl ?? '')
  const [linkUrl, setLink] = useState(item?.linkUrl ?? '')
  const [sort, setSort] = useState(String(item?.sortOrder ?? 0))
  const [starts, setStarts] = useState(toLocalInput(item?.startsAt))
  const [ends, setEnds] = useState(toLocalInput(item?.endsAt))
  const [active, setActive] = useState(item?.isActive ?? true)
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!title.trim()) return onError(t('Укажите заголовок'))
    if (!imageUrl.trim()) return onError(t('Укажите адрес картинки'))
    onSave({ title: title.trim(), imageUrl: imageUrl.trim(), linkUrl: linkUrl.trim() || null, sortOrder: Number(sort) || 0, startsAt: fromLocalInput(starts), endsAt: fromLocalInput(ends), isActive: active })
  }
  return (
    <form className="acc-form" onSubmit={submit} noValidate aria-label={t(item ? 'Правка баннера' : 'Новый баннер')}>
      <Input label={t('Заголовок')} value={title} onChange={(e) => setTitle(e.target.value)} />
      <Input label={t('Адрес картинки')} value={imageUrl} onChange={(e) => setImage(e.target.value)} />
      <Input label={t('Ссылка (необязательно)')} value={linkUrl} onChange={(e) => setLink(e.target.value)} />
      <Input label={t('Порядок')} inputMode="numeric" value={sort} onChange={(e) => setSort(e.target.value)} />
      <Input label={t('Показывать с')} type="datetime-local" value={starts} onChange={(e) => setStarts(e.target.value)} />
      <Input label={t('Показывать до')} type="datetime-local" value={ends} onChange={(e) => setEnds(e.target.value)} />
      <Check label={t('Включён')} checked={active} onChange={setActive} />
      <FormError text={error} />
      <FormActions busy={busy} onCancel={onCancel} />
    </form>
  )
}

export function BannersPage() {
  const { t } = useI18n()
  const c = useCrud({ key: 'adm-banners', list: marketingApi.banners, save: marketingApi.saveBanner, remove: marketingApi.deleteBanner })
  return (
    <>
      <div className="adm-head"><h1>{t('Баннеры')}</h1>{!c.editing && <Button onClick={() => c.open('new')}>{t('Добавить баннер')}</Button>}</div>
      {c.editing && <Form key={c.editing === 'new' ? 'new' : c.editing.id} item={c.editing === 'new' ? null : c.editing} busy={c.save.isPending} error={c.err}
        onSave={(v) => c.save.mutate(v)} onCancel={() => c.open(null)} onError={c.setErr} />}
      {!c.editing && <FormError text={c.err} />}
      <QueryState q={c.q} />
      {c.q.data && (c.q.data.length === 0 ? <Empty icon="box">{t('Баннеров пока нет.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Заголовок')}</th><th>{t('Порядок')}</th><th>{t('Период')}</th><th>{t('Статус')}</th><th></th></tr></thead>
            <tbody>
              {c.q.data.map((b) => (
                <tr key={b.id}>
                  <td>{b.title}<div className="adm-muted">{b.linkUrl ?? ''}</div></td>
                  <td>{b.sortOrder}</td>
                  <td>{b.startsAt ? dateTime(b.startsAt) : '—'} … {b.endsAt ? dateTime(b.endsAt) : '—'}</td>
                  <td>{b.isActive ? <span className="pill ok">{t('Включён')}</span> : <span className="pill">{t('Выключен')}</span>}</td>
                  <td><span className="adm-inline">
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${b.title}`} onClick={() => c.open(b)}>{t('Изменить')}</button>
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${b.title}`} onClick={() => c.confirmRemove(b.id, t('Удалить «{name}»?', { name: b.title }))}>{t('Удалить')}</button>
                  </span></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
    </>
  )
}
