import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '@/shared/ui/Button'
import { Input } from '@/shared/ui/Input'
import { useI18n } from '@/shared/i18n/I18n'
import { adminApi, type RoleTemplate } from './adminApi'
import { superApi, type PermissionGroup } from './superApi'
import { useCrud } from './useCrud'
import { Check, FormActions, FormError, QueryState } from './ui'

type Input_ = { name: string; description: string | null; permissions: string[] }

function Form({ item, catalog, busy, error, onSave, onCancel, onError }: {
  item: RoleTemplate | null; catalog: PermissionGroup[]; busy: boolean; error: string
  onSave: (v: Input_) => void; onCancel: () => void; onError: (m: string) => void
}) {
  const { t } = useI18n()
  const [name, setName] = useState(item?.name ?? '')
  const [description, setDescription] = useState(item?.description ?? '')
  const [permissions, setPermissions] = useState(item?.permissions ?? [])
  const requires = new Map(catalog.flatMap((g) => g.items.map((p) => [p.code, p.requires] as const)))
  // Включая право, добавляем те, без которых сервер его не примет; выключая — убираем зависящие от него.
  const toggle = (code: string, on: boolean) => setPermissions((have) => on
    ? [...new Set([...have, code, ...(requires.get(code) ?? [])])]
    : have.filter((p) => p !== code && !(requires.get(p) ?? []).includes(code)))
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!name.trim()) return onError(t('Укажите название'))
    if (item && !window.confirm(t('Права всех админов с этой ролью изменятся. Продолжить?'))) return
    onSave({ name: name.trim(), description: description.trim() || null, permissions })
  }
  return (
    <form className="adm-form" onSubmit={submit} noValidate aria-label={t(item ? 'Правка роли' : 'Новая роль')}>
      <Input label={t('Название роли')} value={name} onChange={(e) => setName(e.target.value)} />
      <Input label={t('Описание')} value={description} onChange={(e) => setDescription(e.target.value)} />
      {catalog.map((g) => (
        <fieldset key={g.module} className="adm-roles">
          <legend>{g.module}</legend>
          {g.items.map((p) => <Check key={p.code} label={p.description} checked={permissions.includes(p.code)} onChange={(on) => toggle(p.code, on)} />)}
        </fieldset>
      ))}
      <FormError text={error} />
      <FormActions busy={busy} onCancel={onCancel} />
    </form>
  )
}

function Usage({ role }: { role: RoleTemplate }) {
  const { t } = useI18n()
  const q = useQuery({ queryKey: ['adm-role-usage', role.id], queryFn: () => superApi.templateUsage(role.id), retry: false })
  return (
    <section className="adm-panel" aria-label={t('Кто использует: {name}', { name: role.name })}>
      <h2>{t('Кто использует: {name}', { name: role.name })}</h2>
      <QueryState q={q} />
      {q.data?.length === 0 && <p className="adm-muted">{t('Роль никому не назначена.')}</p>}
      <ul className="adm-rows">
        {q.data?.map((u) => <li key={u.id}><span>{u.name} <small className="adm-muted">{u.email}</small></span>{u.isBlocked && <span className="pill">{t('Заблокирован')}</span>}</li>)}
      </ul>
    </section>
  )
}

export function RolesPage() {
  const { t } = useI18n()
  const c = useCrud<RoleTemplate, Input_>({ key: 'adm-role-templates', list: adminApi.roleTemplates, save: superApi.saveTemplate, remove: superApi.deleteTemplate })
  const catalog = useQuery({ queryKey: ['adm-permission-catalog'], queryFn: superApi.catalog, retry: false })
  const [usage, setUsage] = useState<RoleTemplate | null>(null)
  return (
    <>
      <div className="adm-head"><h1>{t('Роли')}</h1>{!c.editing && <Button onClick={() => c.open('new')}>{t('Добавить роль')}</Button>}</div>
      {c.editing && catalog.data && <Form key={c.editing === 'new' ? 'new' : c.editing.id} item={c.editing === 'new' ? null : c.editing} catalog={catalog.data} busy={c.save.isPending} error={c.err}
        onSave={(v) => c.save.mutate(v)} onCancel={() => c.open(null)} onError={c.setErr} />}
      {c.editing && !catalog.data && <QueryState q={catalog} />}
      {!c.editing && <FormError text={c.err} />}
      {usage && <Usage key={usage.id} role={usage} />}
      <QueryState q={c.q} />
      {c.q.data && (
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead><tr><th>{t('Название')}</th><th>{t('Прав')}</th><th></th></tr></thead>
            <tbody>
              {c.q.data.map((r) => (
                <tr key={r.id}>
                  <td>{r.name}{r.isSystem && <span className="pill info">{t('Системная')}</span>}<div className="adm-muted">{r.description}</div></td>
                  <td>{r.permissions.length}</td>
                  <td><span className="adm-inline">
                    <button type="button" className="adm-linkbtn" aria-label={`${t('Кто использует')}: ${r.name}`} onClick={() => setUsage(r)}>{t('Кто использует')}</button>
                    {!r.isSystem && <>
                      <button type="button" className="adm-linkbtn" aria-label={`${t('Изменить')}: ${r.name}`} onClick={() => c.open(r)}>{t('Изменить')}</button>
                      <button type="button" className="adm-linkbtn" aria-label={`${t('Удалить')}: ${r.name}`} onClick={() => c.confirmRemove(r.id, t('Удалить «{name}»?', { name: r.name }))}>{t('Удалить')}</button>
                    </>}
                  </span></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  )
}
