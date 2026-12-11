import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { marketingApi, type Template } from './marketingApi'
import { FormActions, FormError, QueryState, Textarea } from './ui'

const channelName = { Sms: 'SMS', Email: 'E-mail', Push: 'Push' }

function Editor({ item, onDone }: { item: Template; onDone: () => void }) {
  const { t } = useI18n()
  const [title, setTitle] = useState(item.title)
  const [body, setBody] = useState(item.body)
  const save = useMutation({ mutationFn: () => marketingApi.saveTemplate(item.key, item.channel, { title, body }), onSuccess: onDone })
  const reset = useMutation({ mutationFn: () => marketingApi.resetTemplate(item.key, item.channel), onSuccess: onDone })
  const error = save.error ?? reset.error
  const submit = (e: FormEvent) => { e.preventDefault(); reset.reset(); save.mutate() }
  return (
    <form className="acc-form" onSubmit={submit} noValidate aria-label={`${item.description} · ${channelName[item.channel]}`}>
      <h2>{item.description} · {channelName[item.channel]}</h2>
      <Input label={t('Заголовок')} maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
      <Textarea label={t('Текст сообщения')} rows={6} maxLength={1500} value={body} onChange={(e) => setBody(e.target.value)} />
      <p className="adm-muted">
        {t('Подстановки:')} {item.placeholders.map((p) => `{${p}}`).join(', ') || '—'}
        {item.required.length > 0 && ` · ${t('обязательные:')} ${item.required.map((p) => `{${p}}`).join(', ')}`}
      </p>
      <FormError text={error ? messageOf(error) : ''} />
      <FormActions busy={save.isPending} onCancel={onDone} />
      {item.isCustomized && <Button variant="secondary" disabled={reset.isPending}
        onClick={() => { if (window.confirm(t('Вернуть стандартный текст?'))) reset.mutate() }}>{t('Вернуть стандартный')}</Button>}
    </form>
  )
}

export function TemplatesPage() {
  const { t } = useI18n()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['adm-templates'], queryFn: marketingApi.templates, retry: false })
  const [editing, setEditing] = useState<Template | null>(null)
  const done = () => { setEditing(null); void qc.invalidateQueries({ queryKey: ['adm-templates'] }) }
  return (
    <>
      <h1>{t('Шаблоны уведомлений')}</h1>
      {editing && <Editor key={editing.key + editing.channel} item={editing} onDone={done} />}
      <QueryState q={q} />
      {q.data && (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Уведомление')}</th><th>{t('Канал')}</th><th>{t('Текст')}</th><th></th></tr></thead>
            <tbody>
              {q.data.map((x) => (
                <tr key={x.key + x.channel}>
                  <td>{x.description}{x.isCustomized && <div><span className="pill info">{t('Изменён')}</span></div>}</td>
                  <td>{channelName[x.channel]}</td><td>{x.body}</td>
                  <td><button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${x.description}, ${channelName[x.channel]}`} onClick={() => setEditing(x)}>{t('Изменить')}</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  )
}
