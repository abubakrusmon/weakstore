import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { dateTime } from '@/shared/lib/format'
import { useI18n } from '@/shared/i18n/I18n'
import { marketingApi, type PageFull, type PageInput, type PageItem } from './marketingApi'
import { useCrud } from './useCrud'
import { Check, FormActions, FormError, QueryState, Textarea } from './ui'
import { Empty } from '@/shared/ui/Empty'

type FormProps = { busy: boolean; error: string; onSave: (v: PageInput) => void; onCancel: () => void; onError: (m: string) => void }

function Form({ item, busy, error, onSave, onCancel, onError }: FormProps & { item: PageFull | null }) {
  const { t } = useI18n()
  const [title, setTitle] = useState(item?.title ?? '')
  const [slug, setSlug] = useState(item?.slug ?? '')
  const [body, setBody] = useState(item?.body ?? '')
  const [published, setPublished] = useState(item?.isPublished ?? false)
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!title.trim()) return onError(t('Укажите заголовок'))
    if (!/^[a-z0-9]+(-[a-z0-9]+)*$/.test(slug)) return onError(t('Slug: латинские буквы, цифры и дефисы.'))
    if (!body.trim()) return onError(t('Напишите текст страницы'))
    onSave({ title: title.trim(), slug, body, isPublished: published })
  }
  return (
    <form className="acc-form" onSubmit={submit} noValidate aria-label={t(item ? 'Правка страницы' : 'Новая страница')}>
      <Input label={t('Заголовок')} value={title} onChange={(e) => setTitle(e.target.value)} />
      <Input label={t('Адрес страницы (slug)')} value={slug} onChange={(e) => setSlug(e.target.value.toLowerCase().trim())} />
      <Textarea label={t('Текст страницы')} rows={14} maxLength={50000} value={body} onChange={(e) => setBody(e.target.value)} />
      <p className="adm-muted">{t('Разметка: # заголовок, - пункт списка, **жирный**, [текст](https://адрес).')}</p>
      <Check label={t('Опубликована')} checked={published} onChange={setPublished} />
      <FormError text={error} />
      <FormActions busy={busy} onCancel={onCancel} />
    </form>
  )
}

/** Список приходит без текста — перед правкой дочитываем страницу целиком. */
function Edit({ id, ...props }: FormProps & { id: string }) {
  const q = useQuery({ queryKey: ['adm-page', id], queryFn: () => marketingApi.page(id), retry: false, gcTime: 0 })
  return q.data ? <Form item={q.data} {...props} /> : <QueryState q={q} />
}

export function ContentPages() {
  const { t } = useI18n()
  const c = useCrud<PageItem, PageInput>({ key: 'adm-pages', list: marketingApi.pages, save: marketingApi.savePage, remove: marketingApi.deletePage })
  const props: FormProps = { busy: c.save.isPending, error: c.err, onSave: (v) => c.save.mutate(v), onCancel: () => c.open(null), onError: c.setErr }
  return (
    <>
      <div className="adm-head"><h1>{t('Страницы сайта')}</h1>{!c.editing && <Button onClick={() => c.open('new')}>{t('Добавить страницу')}</Button>}</div>
      {c.editing === 'new' && <Form item={null} {...props} />}
      {c.editing && c.editing !== 'new' && <Edit key={c.editing.id} id={c.editing.id} {...props} />}
      {!c.editing && <FormError text={c.err} />}
      <QueryState q={c.q} />
      {c.q.data && (c.q.data.length === 0 ? <Empty icon="log">{t('Страниц пока нет.')}</Empty> : (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Заголовок')}</th><th>Slug</th><th>{t('Изменена')}</th><th>{t('Статус')}</th><th></th></tr></thead>
            <tbody>
              {c.q.data.map((x) => (
                <tr key={x.id}>
                  <td>{x.title}</td><td>{x.slug}</td><td>{dateTime(x.updatedAt)}</td>
                  <td>{x.isPublished ? <span className="pill ok">{t('Опубликована')}</span> : <span className="pill">{t('Черновик')}</span>}</td>
                  <td><span className="adm-inline">
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${x.title}`} onClick={() => c.open(x)}>{t('Изменить')}</button>
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${x.title}`} onClick={() => c.confirmRemove(x.id, t('Удалить «{name}»?', { name: x.title }))}>{t('Удалить')}</button>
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
