import { afterEach, describe, expect, it, vi } from 'vitest'
import { compressImage, fitSize } from './compressImage'

afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals() })

describe('сжатие фото', () => {
  it('длинная сторона не больше 1600', () => {
    expect(fitSize(4000, 3000)).toEqual({ width: 1600, height: 1200 })
    expect(fitSize(3000, 4000)).toEqual({ width: 1200, height: 1600 })
    expect(fitSize(800, 600)).toEqual({ width: 800, height: 600 })
  })

  it('большой снимок превращается в уменьшенный JPEG', async () => {
    vi.stubGlobal('createImageBitmap', async () => ({ width: 4000, height: 3000, close: () => {} }))
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue({ fillRect: () => {}, drawImage: () => {} } as unknown as CanvasRenderingContext2D)
    const toBlob = vi.spyOn(HTMLCanvasElement.prototype, 'toBlob').mockImplementation((done) => done(new Blob(['x'], { type: 'image/jpeg' })))
    const out = await compressImage(new File([new Uint8Array(9000)], 'photo.png', { type: 'image/png' }))
    expect(out.name).toBe('photo.jpg')
    expect(out.type).toBe('image/jpeg')
    expect(toBlob).toHaveBeenCalledWith(expect.any(Function), 'image/jpeg', 0.8)
  })

  it('нечитаемый файл возвращается как есть', async () => {
    vi.stubGlobal('createImageBitmap', async () => { throw new Error('не картинка') })
    const file = new File(['x'], 'a.heic', { type: 'image/heic' })
    expect(await compressImage(file)).toBe(file)
  })
})
