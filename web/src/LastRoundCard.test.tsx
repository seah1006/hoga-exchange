import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import type { LastRound } from './api/contract'
import { LastRoundCard } from './LastRoundCard'

const result: LastRound = { round: '2026-12-08', rank: 1, returnBp: 250, roundPoints: 32, rankBonus: 15, tierBefore: 'coin', tierAfter: 'small' }
const card = () => screen.queryByRole('region', { name: '지난 라운드 결과' })
afterEach(() => { cleanup(); vi.restoreAllMocks(); localStorage.clear() })

test('결과를 표시하고 닫은 라운드만 사용자 ID로 저장한다', () => {
  const first = render(<LastRoundCard userId="u-card" result={result} />)
  expect(card()?.textContent).toContain('2026-12-08 · 1위 · 수익률 2.50%')
  expect(card()?.textContent).toContain('라운드 점수 47점 (보너스 +15)')
  expect(card()?.textContent).toContain('동전주 → 소형주')
  fireEvent.click(within(card()!).getByRole('button', { name: '닫기' }))
  expect(localStorage.getItem('hoga.lastRoundSeen.u-card')).toBe('2026-12-08')
  first.unmount()
  const second = render(<LastRoundCard userId="u-card" result={result} />)
  expect(card()).toBeNull()
  second.rerender(<LastRoundCard userId="u-other" result={result} />)
  expect(card()).not.toBeNull()
  second.rerender(<LastRoundCard userId="u-card" result={{ ...result, round: '2026-12-09', tierAfter: 'coin' }} />)
  expect(card()?.textContent).toContain('동전주 유지')
})

test('로그아웃 상태 또는 이전 기록이 없으면 카드를 표시하지 않는다', () => {
  const view = render(<LastRoundCard result={result} />)
  expect(card()).toBeNull()
  view.rerender(<LastRoundCard userId="u-empty" result={null} />)
  expect(card()).toBeNull()
})

test('로컬 저장소가 막혀 있어도 같은 세션의 닫기는 유지한다', () => {
  const denied = () => { throw new DOMException('Storage disabled', 'SecurityError') }
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(denied)
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(denied)
  const first = render(<LastRoundCard userId="u-denied" result={result} />)
  fireEvent.click(within(card()!).getByRole('button', { name: '닫기' }))
  first.unmount()
  render(<LastRoundCard userId="u-denied" result={result} />)
  expect(card()).toBeNull()
})
