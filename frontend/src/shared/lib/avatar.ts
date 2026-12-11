import { translate } from '@/shared/i18n/I18n'
import { tokenStore } from '@/shared/api/client'

const auth = (): HeadersInit => (tokenStore.get() ? { Authorization: `Bearer ${tokenStore.get()}` } : {})

/** Фото профиля: blob-URL или null, если фото не загружено. */
export async function fetchAvatar(): Promise<string | null> {
  const r = await fetch('/api/avatar', { headers: auth(), credentials: 'include' })
  if (r.status === 404 || r.status === 401) return null
  if (!r.ok) throw new Error('avatar')
  return URL.createObjectURL(await r.blob())
}

/** Квадратная обрезка по центру до 256×256 и JPEG — файл получается в десятки килобайт. */
async function shrink(file: File): Promise<Blob> {
  const bmp = await createImageBitmap(file)
  const side = Math.min(bmp.width, bmp.height)
  const c = document.createElement('canvas')
  c.width = c.height = 256
  c.getContext('2d')!.drawImage(bmp, (bmp.width - side) / 2, (bmp.height - side) / 2, side, side, 0, 0, 256, 256)
  return new Promise((ok, fail) => c.toBlob((b) => (b ? ok(b) : fail(new Error('toBlob'))), 'image/jpeg', 0.85))
}

export async function uploadAvatar(file: File): Promise<void> {
  if (!file.type.startsWith('image/')) throw new Error(translate('Выберите картинку (JPEG, PNG или WebP).'))
  let blob: Blob
  try { blob = await shrink(file) } catch { throw new Error(translate('Не удалось прочитать картинку.')) }
  const r = await fetch('/api/avatar', { method: 'PUT', headers: { ...auth(), 'Content-Type': 'image/jpeg' }, credentials: 'include', body: blob })
  if (!r.ok) throw new Error(translate('Не удалось загрузить фото.'))
}

export async function removeAvatar(): Promise<void> {
  const r = await fetch('/api/avatar', { method: 'DELETE', headers: auth(), credentials: 'include' })
  if (!r.ok) throw new Error(translate('Не удалось удалить фото.'))
}
