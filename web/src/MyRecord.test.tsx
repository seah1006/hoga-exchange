import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import { LastRoundCard } from './LastRoundCard'
import { MyRecord } from './MyRecord'
import { MockMemberSource } from './api/mockMemberSource'
import { ServerMarketSource } from './api/serverMarketSource'

vi.mock('./CandleChart', () => ({ CandleChart: () => null }))
afterEach(() => { cleanup(); localStorage.clear() })

test('라운드 막대와 값 라벨, 확정 시즌 배지와 달성/미달성 업적 6개를 표시한다', async () => {
  const source = new MockMemberSource(42, 0.01)
  await source.register({ nickname: '기록 참가자', email: 'record@example.invalid', password: crypto.randomUUID() })
  render(<MyRecord source={source} />)
  const chart = await screen.findByRole('img', { name: '라운드 점수 막대 그래프' })
  expect(chart.querySelectorAll('rect.record-score')).toHaveLength(2)
  expect(chart.querySelectorAll('rect.record-bonus')).toHaveLength(1)
  for (const label of ['라운드 날짜', '2026-11-25', '2026-11-24', '42점 (+10)', '16점']) {
    expect(within(chart as unknown as HTMLElement).getByText(label)).toBeDefined()
  }
  expect(screen.getByText('2026-W47 · 소형주 · 3위 · 84점')).toBeDefined()
  const cards = document.querySelectorAll('.achievement')
  expect(cards).toHaveLength(6)
  expect(document.querySelector('.achievement.earned')?.textContent).toContain('첫 체결달성 · 2026-11-25')
  expect(document.querySelectorAll('.achievement.muted')).toHaveLength(5)
  expect(screen.getByText('배우는 것: 가격·시간 우선')).toBeDefined()
})

test('비로그인 메뉴를 숨기고 로그아웃 시 개인 기록을 내린다', async () => {
  const guest = new MockMemberSource(42, 0.01)
  const { unmount } = render(<App source={guest} />)
  await screen.findByRole('button', { name: '로그인' })
  expect(screen.queryByRole('button', { name: '내 기록' })).toBeNull()
  unmount()

  const member = new MockMemberSource(42, 0.01)
  await member.register({ nickname: '기록 회원', email: 'record-member@example.invalid', password: crypto.randomUUID() })
  render(<App source={member} />)
  fireEvent.click(await screen.findByRole('button', { name: '내 기록' }))
  expect(await screen.findByRole('heading', { name: '내 기록' })).toBeDefined()
  fireEvent.click(screen.getByText('기록 회원'))
  fireEvent.click(screen.getByRole('button', { name: '로그아웃' }))
  await screen.findByRole('button', { name: '로그인' })
  expect(screen.queryByRole('button', { name: '내 기록' })).toBeNull()
  expect(screen.queryByRole('heading', { name: '내 기록' })).toBeNull()
  expect(screen.getByRole('button', { name: '시장 화면', pressed: true })).toBeDefined()
})

test('지난 결과 카드에는 새 업적이 있을 때만 이름을 표시한다', async () => {
  const source = new MockMemberSource(42, 0.01)
  await source.register({ nickname: '카드 회원', email: 'record-card@example.invalid', password: crypto.randomUUID() })
  const result = (await source.getMySummary())!.lastRound!
  const view = render(<LastRoundCard userId="u-record-card" result={result} />)
  expect(screen.getByText('새 업적: 첫 체결')).toBeDefined()
  view.rerender(<LastRoundCard userId="u-record-card" result={{ ...result, newAchievements: [] }} />)
  expect(screen.queryByText(/새 업적/)).toBeNull()
})

test('서버 소스가 로그인 쿠키와 함께 개인 조회 경로를 사용한다', async () => {
  const fetcher = vi.fn<typeof fetch>().mockImplementation(async () => Response.json([]))
  const source = new ServerMarketSource({ fetcher })
  await Promise.all([source.getMyAchievements(), source.getMyRounds(), source.getMySeasons()])
  expect(fetcher.mock.calls.map(([url, init]) => [url, init?.credentials])).toEqual([
    ['/api/me/achievements', 'include'], ['/api/me/rounds', 'include'], ['/api/me/seasons', 'include'],
  ])
})
