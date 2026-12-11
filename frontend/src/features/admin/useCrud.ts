import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { messageOf } from '@/features/auth/errors'

/** Состояние обычного экрана «список + форма + удаление». */
export function useCrud<Item extends { id: string }, Input>(o: {
  key: string
  list: () => Promise<Item[]>
  save: (id: string | null, input: Input) => Promise<unknown>
  remove: (id: string) => Promise<unknown>
}) {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: [o.key], queryFn: o.list, retry: false })
  /** null — форма закрыта, 'new' — создание, иначе правка. */
  const [editing, setEditing] = useState<Item | 'new' | null>(null)
  const [err, setErr] = useState('')
  const refresh = () => qc.invalidateQueries({ queryKey: [o.key] })
  const open = (item: Item | 'new' | null) => { setEditing(item); setErr('') }
  const save = useMutation({
    mutationFn: (input: Input) => o.save(editing === 'new' || !editing ? null : editing.id, input),
    onSuccess: () => { open(null); void refresh() },
    onError: (e) => setErr(messageOf(e)),
  })
  const remove = useMutation({
    mutationFn: o.remove,
    onSuccess: () => { setErr(''); void refresh() },
    onError: (e) => setErr(messageOf(e)),
  })
  const confirmRemove = (id: string, question: string) => { if (window.confirm(question)) remove.mutate(id) }
  return { q, editing, open, err, setErr, save, confirmRemove, refresh }
}
