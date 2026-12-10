import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { Button } from './Button'

describe('Button', () => {
  it('вызывает onClick', async () => {
    const fn = vi.fn()
    render(<Button onClick={fn}>Купить</Button>)
    await userEvent.click(screen.getByRole('button', { name: 'Купить' }))
    expect(fn).toHaveBeenCalledOnce()
  })
  it('не кликается в disabled', () => {
    render(<Button disabled>Купить</Button>)
    expect(screen.getByRole('button')).toBeDisabled()
  })
})
