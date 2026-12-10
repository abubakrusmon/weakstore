import { describe, expect, it } from 'vitest'
import { discountPercent, money, plural } from './format'

describe('format', () => {
  it('plural', () => {
    expect(plural(1, 'товар', 'товара', 'товаров')).toBe('1 товар')
    expect(plural(3, 'товар', 'товара', 'товаров')).toBe('3 товара')
    expect(plural(5, 'товар', 'товара', 'товаров')).toBe('5 товаров')
    expect(plural(11, 'товар', 'товара', 'товаров')).toBe('11 товаров')
    expect(plural(21, 'товар', 'товара', 'товаров')).toBe('21 товар')
  })
  it('money форматирует сомони', () => {
    expect(money(89990)).toBe('89 990 сом.')
  })
  it('discountPercent', () => {
    expect(discountPercent(80, 100)).toBe(20)
    expect(discountPercent(100, null)).toBe(0)
    expect(discountPercent(100, 90)).toBe(0)
  })
})
