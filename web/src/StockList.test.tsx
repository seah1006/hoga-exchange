import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { StockList } from './StockList'

describe('StockList', () => {
  it('거래 가능한 종목은 HOGA 하나이고 나머지 4개는 상장 예정으로 막혀 있다', () => {
    render(<StockList lastPrice={10_200} basePrice={10_000} />)
    const list = screen.getByRole('navigation', { name: '종목 목록' })
    const buttons = list.querySelectorAll('button')
    expect(buttons).toHaveLength(5)
    expect(buttons[0].getAttribute('aria-current')).toBe('true')
    expect(buttons[0].disabled).toBe(false)
    expect([...buttons].slice(1).every((button) => button.disabled)).toBe(true)
    expect(screen.getAllByText('상장 예정')).toHaveLength(4)
    expect(buttons[0].textContent).toContain('2.00%')
  })
})
