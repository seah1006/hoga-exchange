import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import { RankingPanel } from './Members'
import type { Ranking } from './api/contract'
import { MockMemberSource } from './api/mockMemberSource'
import { FakeHub } from './api/fixtures/fakeHub'
import { ServerMarketSource } from './api/serverMarketSource'

vi.mock('./CandleChart', () => ({ CandleChart: () => null }))
afterEach(() => { cleanup(); vi.useRealTimers() })

test('호가전쟁 브랜딩, 탭 순서와 관리자 메뉴 위치가 맞다', async () => {
  const fetcher: typeof fetch = async (url) => {
    if (url === '/api/auth/me') return Response.json({ id: 'u-test-admin', nickname: '목 관리자', isAdmin: true })
    if (url === '/api/me/summary') return Response.json({ season: '2026-W50', tier: 'blueChip', seasonPoints: 330, seasonRank: 1, nextTierAt: 430, lastRound: null })
    if (url === '/api/auth/csrf') return Response.json({ token: 'fixture' })
    return new Response(null, { status: 404 })
  }
  const source = new ServerMarketSource({ fetcher, createHub: () => new FakeHub() })
  render(<App source={source} />)
  const nav = within(screen.getByRole('navigation', { name: '화면 선택' }))
  expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('호가전쟁')
  expect(screen.getByText('주식 투자 경쟁 게임 · 서버 데이터')).toBeDefined()
  const badge = await screen.findByText('우량주')
  expect(badge.closest('summary')?.textContent).toBe('목 관리자 우량주')
  expect(nav.getAllByRole('button').map((button) => button.textContent)).toEqual(['시장 화면', '라운드 순위', '시즌', '규칙 연구소', '운영', '시연'])
  expect(nav.getByRole('button', { name: '시장 화면', pressed: true })).toBeDefined()
  fireEvent.click(nav.getByRole('button', { name: '시즌' }))
  expect(nav.getByRole('button', { name: '시즌', pressed: true })).toBeDefined()
  await screen.findByText('해당 시즌이 없습니다.')
})

test('회원 요약이 실패해도 목 시장을 표시하고 배지와 결과 카드만 숨긴다', async () => {
  const source = new MockMemberSource(42, 0.01)
  const { nickname } = await source.register({ nickname: '요약 없음', email: 'summary@example.invalid', password: crypto.randomUUID() })
  const load = vi.spyOn(source, 'getMySummary').mockRejectedValueOnce(new Error('summary unavailable'))
  render(<App source={source} />)
  const menu = await screen.findByText(nickname)
  expect(load).toHaveBeenCalledOnce()
  expect(menu.querySelector('.badge')).toBeNull()
  expect(screen.queryByRole('region', { name: '어제 결과' })).toBeNull()
  const market = within(screen.getByRole('region', { name: '시세 요약' }))
  expect(market.getByText('라운드 종료까지')).toBeDefined()
  expect(market.getByRole('timer', { name: '라운드 종료까지' }).textContent).toMatch(/\d{2}:\d{2}:\d{2}$/)
})

const ranking: Ranking = { round: '2026-12-08', updatedAtUtc: '2026-12-08T20:00:00Z', me: null,
  entries: [{ rank: 1, nickname: '순위 참가자', returnBp: 0, valuation: 20_000_000 }] }

test('라운드 점수는 보너스를 합산하고 현재는 예상, 과거는 확정으로 표시한다', async () => {
  const source = new MockMemberSource(42, 1)
  const past = (await source.getRankingRounds())[0]
  vi.spyOn(source, 'getRanking').mockImplementation(async (round) => ({ ...ranking, entries: [{ ...ranking.entries[0], roundPoints: round ? 0 : 20, rankBonus: round ? 0 : 15 }] }))
  render(<RankingPanel source={source} reset={0} />)
  expect(await screen.findByRole('columnheader', { name: '라운드 점수 (예상)' })).toBeDefined()
  expect(screen.getByRole('cell', { name: '35 (+15)' })).toBeDefined()
  fireEvent.change(screen.getByLabelText('조회할 라운드'), { target: { value: past } })
  expect(await screen.findByRole('columnheader', { name: '라운드 점수 (확정)' })).toBeDefined()
  expect(screen.getByRole('cell', { name: '0' })).toBeDefined()
})

test('구 서버 랭킹은 점수 열 없이 기존 순위를 유지한다', async () => {
  const source = new MockMemberSource(42, 1)
  vi.spyOn(source, 'getRanking').mockResolvedValue(ranking)
  render(<RankingPanel source={source} reset={0} />)
  expect(await screen.findByRole('cell', { name: '순위 참가자' })).toBeDefined()
  expect(screen.queryByRole('columnheader', { name: /라운드 점수/ })).toBeNull()
})

test('라운드 카운트다운은 1초마다 갱신하고 시장 탭을 떠나면 멈춘다', async () => {
  vi.useFakeTimers()
  vi.setSystemTime(new Date('2026-12-08T04:59:59+09:00'))
  const source = new MockMemberSource(42, 0.01)
  render(<App source={source} />)
  await act(async () => {})
  const time = () => screen.getByRole('timer', { name: '라운드 종료까지' }).textContent
  expect(time()).toContain('00:00:01')
  act(() => vi.advanceTimersByTime(1000))
  expect(time()).toContain('24:00:00')
  const timers = vi.getTimerCount()
  await act(async () => { fireEvent.click(screen.getByRole('button', { name: '규칙 연구소' })) })
  expect(screen.queryByRole('timer', { name: '라운드 종료까지' })).toBeNull()
  expect(vi.getTimerCount()).toBe(timers - 1)
})

test('로그아웃하면 실제 시장의 결과 카드와 등급 배지가 사라진다', async () => {
  const source = new MockMemberSource(42, 0.01)
  await source.register({ nickname: '결과 확인', email: 'result@example.invalid', password: crypto.randomUUID() })
  render(<App source={source} />)
  expect(await screen.findByRole('region', { name: '어제 결과' })).toBeDefined()
  fireEvent.click(screen.getByText('결과 확인'))
  fireEvent.click(screen.getByRole('button', { name: '로그아웃' }))
  expect(await screen.findByRole('button', { name: '로그인/가입' })).toBeDefined()
  expect(screen.queryByRole('region', { name: '어제 결과' })).toBeNull()
  expect(screen.queryByText('동전주')).toBeNull()
})
